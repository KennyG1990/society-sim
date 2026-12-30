#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>People don't all decide alike, but they don't do anything foolish either (docs/judgment.md).</summary>
internal static class OwnEyesContract
{
    internal static void Check(string directory)
    {
        Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 2 }, ThirtyLives, ClearlyBetter, NothingLeft, HowPicky, RightHere, GoesOn, TwoSteps, CupForNothing, TeaBehindTheFire, LooksAround, GetsSomewhere, NotAroundTheHill, TheNearest, LastMoment, OwnBed, FreeTime, InDanger, OwnMoment, SameAsTold, AlwaysTheSame, () => Kept(directory), Refused);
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

    private sealed record Meal(string Id, int Far, string Does, int Gives, int Takes = 1);
    private static EngineSession Fed(string who, (string Place, int Far, int Gives)[] food, int level, bool storm = false) => Knows(who, [.. food.Select(f => new Meal(f.Place, f.Far, f.Place, f.Gives))], level, storm);

    // Somebody at home who gets hungry and has been to every place where there's food.
    private static EngineSession Knows(string who, Meal[] food, int level, bool storm = false, int threshold = 80)
    {
        var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0, 8)); int map = 0; game.DefineNeed(new("use", 100, 0)); game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "food", 100)); game.AddNeed(new(who, "use", 90));
        foreach (var f in food.DistinctBy(f => f.Does)) { game.DefineResource(new(f.Does, 10_000)); game.DefineAction(new("eat-" + f.Does, 1, f.Does, 1, f.Takes, [new("food", f.Gives)]) { Discretionary = threshold < 80 ? true : null }); }
        var away = food.Where(f => f.Far > 0).ToArray(); foreach (var f in food) game.SupplyTarget(new(f.Id, f.Does, 900, 1));
        foreach (var f in away) { game.DefineResource(new("view-" + f.Id, 1_000)); game.DefineAction(new("look-" + f.Id, 1, "view-" + f.Id, 1, 1, [new("use", 1)])); game.SupplyTarget(new("view-" + f.Id, "view-" + f.Id, 900, 1)); }
        game.SetupAutonomy(new([new("home", [.. away.Select(f => f.Id + "-yard")], [.. food.Except(away).Select(f => f.Id)]), .. away.Select(f => new Site(f.Id + "-yard", ["home"], [f.Id, "view-" + f.Id]))], Retention: 5_000)); foreach (var f in away) { game.ReviseHabitat(new(++map, "connect", "home", f.Id + "-yard", f.Far)); game.ReviseHabitat(new(++map, "connect", f.Id + "-yard", "home", f.Far)); }
        // They've been everywhere and are at home again before they get hungry, so they choose between all of them.
        game.EnrollActor(new(who, "home", threshold)); long now = 0;
        foreach (var f in away) { game.SetCommitment(new(who, "look-" + f.Id, "guild", 1, "look-" + f.Id, now, now + 60, 90, "view-" + f.Id)); game.ReportDirection(new(who, "look-" + f.Id, 1, 1, now, now + 60, f.Id + "-yard", "view-" + f.Id, "town", "reported")); Require(Play(game, now += 60).Any(e => e.Kind == "completed"), $"Setup: {who} looks at {f.Id}."); }
        Require(game.ReadAutonomy(new(who)).Actor!.Place == "home", "Setup: at home again."); game.ReportNeedDelta(new("taste", "hungry", who, "food", level - 100, now, "test", "test"));
        if (storm) { foreach (string roof in (string[])["home", .. away.Select(f => f.Id + "-yard")]) game.ReviseHabitat(new(++map, "shelter", roof)); game.ReportHazard(new("storm", "global", 1, "storm", now, 1, "sky")); }
        return game;
    }

    private static string Eats(EngineSession game) => Play(game, game.ReadAutonomy(new()).Tick + 60).First(e => e.Kind == "completed").Step!.TargetId!;
    private static Dictionary<string, int> Count(Func<string, string> what) => People("p", 40).Select(what).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());

    // They don't go next door for the bread that they have at home, but some of them do for the stew. And something else to do later doesn't make them any less picky.
    private static void RightHere()
    {
        foreach (bool later in new[] { false, true })
        {
            var ate = Count(w =>
            {
                using var game = Knows(w, [new("here", 0, "bread", 60, 3), new("next", 1, "bread", 60, 3), new("stall", 1, "stew", 60, 3)], 50); long now = game.ReadAutonomy(new()).Tick;
                if (later) { game.SetCommitment(new(w, "later", "guild", 1, "look-stall", now + 200, now + 260, 90, "view-stall")); game.ReportDirection(new(w, "later", 1, 1, now, now + 260, "stall-yard", "view-stall", "town", "reported")); }
                return Eats(game);
            });
            Require(ate.Count == 2 && !ate.ContainsKey("next") && ate.Values.Min() > 8, $"{(later ? "With a promise" : "With nothing else to do")}: {JsonSerializer.Serialize(ate)}");
        }
        // Two different things can be about as far, even if one of them alone would be too far for the same.
        var apart = Count(w => { using var game = Knows(w, [new("near", 4, "bread", 60, 3), new("off", 7, "stew", 60, 3)], 50); return Eats(game); }); Require(apart.Count == 2 && apart.Values.Min() > 4, $"4 and 7 away: {JsonSerializer.Serialize(apart)}");
        // Nobody goes into danger because they like what's there.
        var fire = Count(w => { using var game = Knows(w, [new("near", 4, "bread", 60, 3), new("off", 4, "stew", 60, 3)], 50); game.ReportHazard(new("fire", "site", 1, "fire", game.ReadAutonomy(new()).Tick, 1, "sky", ["off-yard"])); return Eats(game); }); Require(fire.Count == 1 && fire.ContainsKey("near"), $"With a small fire: {JsonSerializer.Serialize(fire)}");
        // In their free time, too, something else can be next door.
        var free = Count(w => { using var game = Knows(w, [new("here", 0, "carve", 40, 3), new("next", 1, "sing", 40, 3)], 60, threshold: 40); game.SetDiscretionaryPolicy(new(w, 1, new(true, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 10))); return Eats(game); }); Require(free.Count == 2 && free.Values.Min() > 8, $"In their free time: {JsonSerializer.Serialize(free)}");
    }

    // Whoever is on the way to the inn goes on, even if there's something about as good right here that they'd have liked more.
    private static void GoesOn()
    {
        var ate = Count(w =>
        {
            using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0, 8)); game.DefineNeed(new("use", 100, 0)); foreach (var (a, gives, takes, there) in new[] { ("bread", 60, 10, false), ("stew", 60, 10, true), ("look", 1, 1, true) }) { game.DefineResource(new(a, 1_000)); game.DefineAction(new(a, 1, a, 1, takes, [new(a == "look" ? "use" : "food", gives)])); if (there) game.SupplyTarget(new(a, a, 900, 1)); }
            game.SetupAutonomy(new([new("home", ["square"], []), new("square", ["home", "inn"], []), new("inn", ["square"], ["stew", "look"])], Retention: 5_000)); int map = 0; foreach (var (from, to, far) in new[] { ("home", "square", 2), ("square", "inn", 3) }) { game.ReviseHabitat(new(++map, "connect", from, to, far)); game.ReviseHabitat(new(++map, "connect", to, from, far)); }
            game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", 100)); game.AddNeed(new(w, "use", 90)); game.EnrollActor(new(w, "home", 80)); game.SetCommitment(new(w, "look", "guild", 1, "look", 0, 60, 90, "look")); game.ReportDirection(new(w, "look", 1, 1, 0, 60, "inn", "look", "town", "reported")); Require(Play(game, 60).Any(e => e.Kind == "completed") && game.ReadAutonomy(new(w)).Actor!.Place == "home", $"Setup: {w} has seen the inn.");
            game.ReportNeedDelta(new("taste", "hungry", w, "food", -50, 60, "test", "test")); Play(game, 61); Require(game.ReadAutonomy(new(w)).Actor!.Step is { Destination: "square" or "inn" }, $"Setup: {w} is on the way."); game.SupplyTarget(new("bread", "bread", 900, 1)); game.ReviseHabitat(new(++map, "attach", "square", "bread")); return Eats(game);
        });
        Require(ate.Count == 1 && ate.ContainsKey("stew"), JsonSerializer.Serialize(ate));
    }

    // Tea needs a cup first, broth doesn't. What counts is what they get in the end, so whoever fetches a cup also drinks the tea. And if they're cold, all of them take what warms more, however many cups they have.
    private static void TwoSteps()
    {
        foreach (var (warm, some) in new[] { (50, true), (0, false) })
        {
            var did = Count(w =>
            {
                using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("warmth", 100, 0, 50)); game.DefineNeed(new("cup", 100, 0, 1));
                foreach (var (does, effects) in new (string, NeedEffect[])[] { ("fetch", [new("cup", 10)]), ("tea", [new("warmth", 48), new("cup", -90)]), ("broth", [new("warmth", 44)]) }) { game.DefineResource(new(does, 1_000)); game.DefineAction(new(does, 1, does, 1, does == "broth" ? 2 : 1, effects)); game.SupplyTarget(new(does, does, 900, 1)); }
                game.SetupAutonomy(new([new("home", [], ["fetch", "tea", "broth"])])); game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "warmth", warm)); game.AddNeed(new(w, "cup", 85)); game.EnrollActor(new(w, "home", 60)); return string.Join(" ", Play(game, 12).Where(e => e.Kind == "completed").Take(2).Select(e => e.Step!.TargetId).TakeWhile((t, i) => i == 0 || t != "fetch"));
            });
            Require(did.Keys.Where(k => k.StartsWith("fetch")).All(k => k == "fetch tea") && did.GetValueOrDefault("fetch tea") > 8 && did.Keys.Any(k => k.StartsWith("broth")) == some, $"With {warm} left: {JsonSerializer.Serialize(did)}");
        }
    }

    // If the tea is where it burns a little, nobody even fetches the cup for it. Broth is just as good.
    private static void CupForNothing()
    {
        foreach (bool burns in new[] { false, true })
        {
            var did = Count(w =>
            {
                using var game = Knows(w, [new("stove", 0, "broth", 48, 3), new("inn", 1, "tea", 45)], 50); game.DefineNeed(new("cup", 10, 0, 1)); game.AddNeed(new(w, "cup", 3)); game.DefineResource(new("shelf", 1_000)); game.SupplyTarget(new("shelf", "shelf", 900, 1)); game.ReviseHabitat(new(3, "attach", "home", "shelf"));
                game.DefineAction(new("fetch", 1, "shelf", 1, 1, [new("cup", 2)])); game.DefineAction(new("eat-tea", 2, "tea", 1, 1, [new("food", 45), new("cup", -5)])); if (burns) game.ReportHazard(new("fire", "site", 1, "fire", game.ReadAutonomy(new()).Tick, 1, "sky", ["inn-yard"]));
                return Eats(game);
            });
            Require(did.ContainsKey("shelf") == !burns && did.ContainsKey("stove"), $"{(burns ? "With" : "Without")} a fire at the inn: {JsonSerializer.Serialize(did)}");
        }
    }

    // Nobody knows where there's food. Everybody begins with one of the near places, never with the far one or the one that burns, and nobody looks twice at the same place before they've seen all of them.
    private static void LooksAround()
    {
        // The same for people who soon forget what they've seen, as long as they know that they've looked there.
        foreach (var (memory, longer) in new[] { (5_000, 1), (24, 1), (500_000, 100) })
        {
            var first = Count(w =>
            {
                using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("bread", 1, "bread", 1, 1, [new("food", 60)])); game.SupplyTarget(new("bread", "bread", 900, 1)); int map = 0;
                (string Place, int Far)[] places = [("barn", 8), ("cove", 8), ("den", 10), ("elm", 10), ("fen", 32), ("glen", 8)]; game.SetupAutonomy(new([new("home", [.. places.Select(p => p.Place)], []), .. places.Select(p => new Site(p.Place, ["home"], p.Place == "fen" ? ["bread"] : []))], Retention: memory));
                foreach (var (place, far) in places) { game.ReviseHabitat(new(++map, "connect", "home", place, far * longer)); game.ReviseHabitat(new(++map, "connect", place, "home", far * longer)); }
                game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", 50)); game.EnrollActor(new(w, "home", 80)); game.ReportHazard(new("fire", "site", 1, "fire", 0, 1, "sky", ["glen"]));
                string[] went = [.. Play(game, 180 * longer, step: longer).Where(e => e.Kind == "arrived" && e.SiteId != "home").Select(e => e.SiteId!)]; int all = Array.IndexOf(went, "fen"); Require(all >= 4 && went.Take(all).Distinct().Count() == all, $"{w} goes to {string.Join(", ", went)}."); return went[0];
            });
            Require(first.Count == 4 && !first.ContainsKey("fen") && !first.ContainsKey("glen"), $"With a memory of {memory} and ways {longer} times as long: {JsonSerializer.Serialize(first)}");
        }
    }

    private static void Roads(EngineSession game, params (string From, string To, int Far)[] roads) { int map = 0; foreach (var (from, to, far) in roads) { game.ReviseHabitat(new(++map, "connect", from, to, far)); game.ReviseHabitat(new(++map, "connect", to, from, far)); } }

    // What's about as near is something else at every step. From the square it's the cove behind home, and from home it's the den behind the square. Whoever has set off for one of them gets there.
    private static void GetsSomewhere()
    {
        foreach (var (memory, news) in new[] { (5_000, ""), (30, ""), (5_000, "fire"), (5_000, "empty") })
        {
            int turned = 0; var ate = Count(w =>
            {
                using var game = EngineSession.Connect(World("hill", "own") with { Enable = ["identity", "behavior", "social"] }); game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("bread", 1_000_000)); game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)])); foreach (string f in new[] { "barn", "cove", "den" }) game.SupplyTarget(new(f, "bread", 900, 1));
                game.SetupAutonomy(new([new("home", ["barn", "cove", "square"], []), new("square", ["den", "home"], []), new("barn", ["home"], ["barn"]), new("cove", ["home"], ["cove"]), new("den", ["square"], ["den"])], Retention: memory)); Roads(game, ("home", "square", 1), ("home", "barn", 11), ("home", "cove", 17), ("square", "den", 13));
                game.BindActor(new(w, w, "person", Capabilities: ["witness"])); game.AddNeed(new(w, "food", 70)); game.EnrollActor(new(w, "home", 60)); var log = new List<LifeEvent>(); long now = 0; while (game.ReadAutonomy(new(w)).Actor!.Lookout?.Toward is null or "square") log.AddRange(Play(game, ++now));
                // They've seen the square and are on the way back when they hear that it burns at the cove, or that there's nothing.
                bool cove = game.ReadAutonomy(new(w)).Actor!.Lookout!.Toward == "cove"; if (cove) turned++;
                if (news == "fire") game.ReportHazard(new("fire", "site", 1, "fire", now, 1, "sky", ["cove"])); if (news == "empty") game.RecordSocial(new("rumor", now, w, "see", Subject: "cove", Predicate: "availability", Value: "empty", Until: 500));
                log.AddRange(Play(game, now + 60)); string where = string.Join(" ", log.Where(e => e.Kind == "arrived").Take(12).Select(e => $"{e.SiteId}@{e.Tick}")); var first = log.FirstOrDefault(e => e.Kind == "completed"); Require(first != null, $"Memory {memory}, {news}: {w} walks to and fro: {where}");
                if (cove) Require((first!.Step!.TargetId == "cove") == (news == ""), $"{news}: {w} set off for the cove, {where}"); return first!.Step!.TargetId!;
            });
            Require(turned > 8 && ate.Count == (news == "" ? 3 : 2) && ate.Values.Min() > 5, $"Memory {memory}, {news}: {turned} set off for the cove, {JsonSerializer.Serialize(ate)}");
        }
    }

    // They've set off for the cove, which is six away. Then the bridge closes, or it burns there. The only other way is a long one, and there's still a barn that they haven't seen.
    private static void NotAroundTheHill()
    {
        foreach (string what in new[] { "", "closed", "fire" })
        {
            const int round = 100;
            int cove = 0, hill = 0; foreach (string w in People("p", 40))
            {
                using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0)); game.DefineNeed(new("use", 100, 0)); game.DefineResource(new("bread", 1_000)); game.DefineResource(new("view", 1_000)); game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 50)])); game.DefineAction(new("look", 1, "view", 1, 1, [new("use", 1)]));
                foreach (string x in new[] { "cove", "barn" }) game.SupplyTarget(new(x, "bread", 900, 1)); foreach (string x in new[] { "bank", "hill" }) game.SupplyTarget(new("view-" + x, "view", 900, 1));
                game.SetupAutonomy(new([new("home", ["barn", "gate", "hill"], []), new("gate", ["bank", "home"], []), new("bank", ["cove", "gate"], ["view-bank"]), new("hill", ["cove", "home"], ["view-hill"]), new("cove", ["bank", "hill"], ["cove"]), new("barn", ["home"], ["barn"])], Retention: 5_000)); Roads(game, ("home", "gate", 2), ("gate", "bank", 2), ("bank", "cove", 2), ("home", "hill", round), ("hill", "cove", round), ("home", "barn", 8));
                game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", 100)); game.AddNeed(new(w, "use", 90)); game.EnrollActor(new(w, "home", 60)); long now = 0; int walk = 2 * round + 30;
                foreach (string x in new[] { "bank", "hill" }) { game.SetCommitment(new(w, "go-" + x, "guild", 1, "look", now, now + walk, 90, "view-" + x)); game.ReportDirection(new(w, "go-" + x, 1, 1, now, now + walk, x, "view-" + x, "town", "reported")); Play(game, now += walk); }
                var me = game.ReadAutonomy(new(w)).Actor!; Require(me.Place == "home" && me.Sightings.Length == 4 && me.Sightings.All(x => x.SiteId is not ("cove" or "barn")), $"Setup: {w} is at {me.Place} and knows {string.Join(" ", me.Sightings.Select(x => x.SiteId))}.");
                game.ReportNeedDelta(new("taste", "hungry", w, "food", -50, now, "test", "test")); var log = Play(game, now + 1); bool there = game.ReadAutonomy(new(w)).Actor!.Lookout!.Toward == "cove"; if (there) cove++;
                if (what == "closed") game.SetPassage(new("bank", "cove", false, 1)); if (what == "fire") game.ReportHazard(new("fire", "site", 1, "fire", now + 1, 1, "sky", ["bank"]));
                log.AddRange(Play(game, now + 60)); if (log.Any(e => e.Kind == "arrived" && e.SiteId == "hill")) hill++; Require(log.Any(e => e.Kind == "completed"), $"{what}: {w} finds nothing: {string.Join(" ", log.Where(e => e.Kind == "arrived").Select(e => $"{e.SiteId}@{e.Tick - now}"))}");
            }
            Require(cove is > 8 and < 32 && hill == 0, $"{what}: {cove} of 40 set off for the cove, and {hill} go around by the hill.");
        }
    }

    // With nothing left of anything, or if it burns where they are, nobody goes farther than they have to. Not even if they've set off for something else before.
    private static void TheNearest()
    {
        foreach (var (level, fire, all) in new[] { (50, false, false), (0, false, true), (50, true, true), (-50, false, true) })
        {
            var went = Count(w =>
            {
                using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 50)])); (string Place, int Far)[] at = [("a", 10), ("b", 12), ("c", 15)]; foreach (var (x, _) in at) game.SupplyTarget(new(x, "bread", 900, 1));
                game.SetupAutonomy(new([new("home", ["a", "b", "c"], []), .. at.Select(x => new Site(x.Place, ["home"], [x.Place]))], Retention: 5_000)); Roads(game, [.. at.Select(x => ("home", x.Place, x.Far))]); game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", Math.Abs(level))); if (level < 0) { game.DefineNeed(new("water", 100, 0)); game.AddNeed(new(w, "water", 0)); } game.EnrollActor(new(w, "home", 75));
                if (fire) game.ReportHazard(new("fire", "site", 3, "fire", 0, 1, "sky", ["home"])); return Play(game, 40).First(e => e.Kind == "arrived").SiteId!;
            });
            Require(all ? went.Count == 1 && went.ContainsKey("a") : went.Count == 3 && went.Values.Min() > 5, $"With {level} left{(fire ? ", and it burns" : "")}: {JsonSerializer.Serialize(went)}");
        }
    }

    // Broth at home, or a cup from the shed and then tea at the stove. The straight way to the stove is safe, but from the shed it leads through the yard. If it burns there, nobody likes tea that much.
    private static void TeaBehindTheFire()
    {
        foreach (bool burns in new[] { false, true })
        {
            int through = 0; string[] around = ["shed", "yard", "stove"]; var did = Count(w =>
            {
                using var game = EngineSession.Connect(World("taste", "own")); int map = 0; long now = 0; game.DefineNeed(new("warmth", 100, 0, 50)); game.DefineNeed(new("cup", 100, 0)); game.DefineNeed(new("use", 100, 0));
                foreach (var (does, takes, effects) in new (string, int, NeedEffect[])[] { ("fetch", 1, [new("cup", 10)]), ("tea", 1, [new("warmth", 48), new("cup", -90)]), ("broth", 5, [new("warmth", 47)]), ("look", 1, [new("use", 1)]) }) { game.DefineResource(new(does, 1_000)); game.DefineAction(new(does, 1, does, 1, takes, effects)); if (does != "look") game.SupplyTarget(new(does, does, 900, 1)); }
                game.SetupAutonomy(new([new("home", ["shed", "stove"], ["broth"]), new("shed", ["yard"], ["fetch"]), new("yard", ["stove"], []), new("stove", ["home"], ["tea"])], Retention: 5_000)); game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "warmth", 100)); game.AddNeed(new(w, "cup", 85)); game.AddNeed(new(w, "use", 90)); game.EnrollActor(new(w, "home", 60));
                foreach (string s in around) { game.SupplyTarget(new("look-" + s, "look", 900, 1)); game.ReviseHabitat(new(++map, "attach", s, "look-" + s)); }
                foreach (string s in around) { game.SetCommitment(new(w, "go-" + s, "guild", 1, "look", now, now + 30, 90, "look-" + s)); game.ReportDirection(new(w, "go-" + s, 1, 1, now, now + 30, s, "look-" + s, "town", "reported")); Play(game, now += 30); }
                Require(game.ReadAutonomy(new(w)).Actor is { Place: "home", Sightings.Length: 4 }, "Setup: they've been everywhere."); game.ReportNeedDelta(new("taste", "cold", w, "warmth", -50, now, "test", "test")); int cup = game.ReadBehavior(new(w)).Levels!.First(l => l.NeedId == "cup").Level; if (cup != 85) game.ReportNeedDelta(new("taste", "cup", w, "cup", 85 - cup, now, "test", "test"));
                if (burns) game.ReportHazard(new("fire", "site", 1, "fire", now, 1, "sky", ["yard"])); var log = Play(game, now + 25); if (log.Any(e => e.Kind == "arrived" && e.SiteId == "yard")) through++; return log.First(e => e.Kind == "completed").Step!.ActionId!;
            });
            Require(burns ? through == 0 : through > 8 && did["fetch"] == through && did["broth"] > 8, $"{(burns ? "It burns in the yard" : "All is calm")}: {through} go through it, {JsonSerializer.Serialize(did)}");
        }
    }

    // Whoever only gets up at the last moment still gets there in time. A moment of their own can't cost them more than a tenth of what the game says.
    private static void LastMoment()
    {
        foreach (var (threshold, far) in new[] { (10, 6), (20, 15), (40, 33) }) foreach (string w in People("p", 40))
        {
            using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 90)])); game.SupplyTarget(new("bread", "bread", 900, 1)); game.SetupAutonomy(new([new("home", ["inn"], []), new("inn", ["home"], ["bread"])], Retention: 5_000)); Roads(game, ("home", "inn", far));
            game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", 80)); game.EnrollActor(new(w, "home", threshold)); for (int t = 1; t <= 400; t++) { Play(game, t); Require(game.ReadBehavior(new(w)).Levels![0].Level > 0, $"At {threshold}, {far} away, {w} has nothing left at {t}."); }
        }
    }

    // They get up from this bed at 80 %. Whoever would like to rest from 82 % on stays there all the same and doesn't look for another bed.
    private static void OwnBed()
    {
        foreach (var (stop, later) in new[] { (77, false), (80, false), (100, false), (80, true) }) foreach (string w in People("p", 40))
        {
            using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("rest", 100, 1)); game.SetupAutonomy(new([new("home", ["hill", "wood"], []), new("wood", ["home"], []), new("hill", ["home"], [])], Retention: 5_000)); Roads(game, ("home", "wood", 5), ("home", "hill", 6)); int n = 0; long lay = 0, slept = 0;
            game.DefineSustainedActivity(new("sleep", 1, "home", 1, 1, 400, [new("rest", 4)], StopThreshold: later ? 100 : stop, SafeToInterruptBeforeMin: true)); game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "rest", 100)); game.EnrollActor(new(w, "home", 75));
            // A new version of the bed counts from then on.
            if (later) { Play(game, 5); game.DefineSustainedActivity(new("sleep", 2, "home", 1, 1, 400, [new("rest", 4)], StopThreshold: stop, SafeToInterruptBeforeMin: true)); }
            for (long t = game.ReadAutonomy(new()).Tick + 1; t <= 300; t++)
            {
                Require(Play(game, t).All(e => e.Kind != "arrived"), $"Until {stop}: {w} leaves the bed at {t} to look for one.");
                foreach (var o in game.SustainedActivityStatus(new(w)).Active) { string phase = o.State == "entering" ? "entered" : o.Decision == "endEarly" || o.State == "releasing" ? "released" : "occupied"; if (phase == "entered") lay = t; if (phase == "released") slept++; game.ReportSustainedActivity(new("taste", "e" + ++n, w, o.OccurrenceId, o.ActivityId, phase, t, (int)(t - lay))); }
            }
            Require(slept > 2, $"{w} sleeps {slept} times.");
        }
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
        foreach (var (level, fun, big, small, ticks, joy, way, some) in new[] { (50, 80, 30, 28, 2, 1, 0, true), (50, 80, 30, 27, 2, 1, 0, true), (50, 80, 30, 26, 2, 1, 0, false), (80, 80, 20, 13, 2, 1, 0, true), (80, 80, 20, 12, 2, 1, 0, false), (0, 80, 30, 29, 2, 1, 0, false), (50, 80, 30, 30, 3, 1, 0, true), (50, 80, 30, 30, 4, 1, 0, false), (80, 0, 20, 19, 2, 1, 0, false), (50, 2, 30, 28, 2, -1, 0, true), (50, 80, 30, 30, 2, 1, 1, true), (50, 80, 30, 30, 2, 1, 2, false) })
        {
            using var game = EngineSession.Connect(World("taste", "own")); game.DefineNeed(new("food", 100, 0)); game.DefineNeed(new("fun", 100, 0));
            foreach (var (a, gives, takes) in new[] { ("big", big, 2), ("small", small, ticks) }) { game.DefineResource(new(a, 1_000)); game.DefineAction(new(a, 1, a, 1, takes, [new("food", gives), new("fun", joy)])); game.SupplyTarget(new(a, a, 900, 1)); }
            int took = People("p", 60).Count(w => { game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "food", level)); game.AddNeed(new(w, "fun", fun)); return game.ChooseAction(new(w, 1, 0, [new("small", way), new("big")])).Intent!.ActionId == "small"; });
            Require(some ? took is > 10 and < 50 : took == 0, $"With {level} and {fun} left, {took} of 60 take {small} in {ticks}, {way} away, instead of {big} in 2.");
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

    // Everybody gets up at a moment of their own, but never far from what the game says, and at another one for each need. At 100 it's always.
    private static void OwnMoment()
    {
        int[] Leaves(string need, int threshold)
        {
            using var game = EngineSession.Connect(World("village", "own")); game.DefineNeed(new(need, 100, 1)); game.SetupAutonomy(new([new("home", ["inn"], []), new("inn", ["home"], [])])); string[] who = People("p", 40);
            foreach (string w in who) { game.BindActor(new(w, w, "person")); game.AddNeed(new(w, need, 100)); game.EnrollActor(new(w, "home", threshold)); }
            var left = Play(game, 120).Where(e => e.Kind == "explore").GroupBy(e => e.ActorId!).ToDictionary(g => g.Key, g => 100 - (int)g.First().Tick); return [.. who.Select(w => left.GetValueOrDefault(w, -99))];
        }
        // They get up at the first tick at which there's less left than their own number.
        foreach (var (threshold, low, high, many) in new[] { (70, 62, 76, 12), (20, 17, 21, 4), (4, 3, 3, 1), (97, 87, 98, 8), (100, 99, 100, 1) }) { var left = Leaves("food", threshold); Require(left.Min() >= low && left.Max() <= high && left.Distinct().Count() >= many, $"At {threshold} they leave between {left.Min()} and {left.Max()}, {left.Distinct().Count()} different moments."); }
        int other = Leaves("food", 70).Zip(Leaves("fun", 70)).Count(x => x.First != x.Second); Require(other > 30, $"Only {other} of 40 have another moment for another need.");
    }

    // Whoever gets up a bit earlier lives exactly like somebody with that threshold, in everything: naps, free time, company, looking around and helping each other. There's one thing of each kind, so taste has no say.
    private static void SameAsTold()
    {
        int differ = 0; var seen = new HashSet<string>();
        foreach (string who in People("p", 24))
        {
            EngineSession Live(string how, int threshold, bool alone)
            {
                var game = EngineSession.Connect(new(1, "village", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = how }); game.DefineNeed(new("strength", 100, 1)); int map = 0;
                foreach (var (does, gives, takes, free) in new[] { ("meal", 45, 3, false), ("whittle", 6, 2, true) }) { game.DefineResource(new(does, 1_000_000)); game.DefineAction(new(does, 1, does, 1, takes, [new("strength", gives)]) { Discretionary = free ? true : null }); game.SupplyTarget(new(does, does, 900_000, 1)); }
                game.SetupAutonomy(new([new("home", ["green"], ["whittle"]), new("green", ["home", "inn"], []) { Tags = ["meet"] }, new("inn", ["green"], ["meal"])], Retention: 5_000));
                foreach (var (from, to, far) in new[] { ("home", "green", 3), ("green", "inn", 2) }) { game.ReviseHabitat(new(++map, "connect", from, to, far)); game.ReviseHabitat(new(++map, "connect", to, from, far)); }
                if (!alone) game.DefineSustainedActivity(new("nap", 1, "home", 2, 4, 40, [new("strength", 1)], StopThreshold: 90, SafeToInterruptBeforeMin: true)); if (!alone) game.DefineSustainedActivity(new("evening", 1, "green", 2, 4, 20, [new("strength", 1)], WindowStart: 90, WindowEnd: 110, Period: 120, SafeToInterruptBeforeMin: true));
                foreach (string w in alone ? [who] : new[] { who, "ben" }) { game.BindActor(new(w, w, "person")); game.AddNeed(new(w, "strength", 100)); game.EnrollActor(new(w, "home", w == "ben" ? 100 : threshold)); if (!alone) game.SetDiscretionaryPolicy(new(w, 1, new(true, 6, 2, 0, 100, 25, GatheringTags: ["meet"]) { CompanyWeight = 40 })); }
                if (!alone) { game.RecordSocial(new($"{who}-ben", 0, who, "bond", "ben") { Affinity = 60 }); }
                return game;
            }
            int leaves; using (var game = Live("own", 60, true)) leaves = 100 - (int)Play(game, 100).First(e => e.Kind == "explore").Tick + 1;
            string Lived(string how, int threshold) { using var game = Live(how, threshold, false); var log = Play(game, 150); game.ReportNeedDelta(new("village", "cold", who, "strength", -9, 150, "sky", "rain", Wake: true)); log.AddRange(Play(game, 500)); foreach (var e in log) seen.Add(e.Kind); return string.Join(" ", log.Select(e => $"{e.Tick}:{e.ActorId}:{e.Kind}:{e.SiteId}")); }
            string own = Lived("own", 60), told = Lived("exact", leaves), other = Lived("exact", 60); Require(own == told, $"{who}, who gets up at {leaves}: {First(own, told)}"); differ += own == other ? 0 : 1;
        }
        Require(differ > 15, $"{differ} of 24 live as if they had another threshold. {string.Join(" ", seen)}");
        static string First(string a, string b) { string[] x = a.Split(' '), y = b.Split(' '); int i = Enumerable.Range(0, Math.Min(x.Length, y.Length)).FirstOrDefault(i => x[i] != y[i], Math.Min(x.Length, y.Length) - 1); return $"{x[i]}, and with that threshold {y[i]}"; }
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
