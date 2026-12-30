#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>A roof halfway, when they look again, and when what has failed is forgotten (#565).</summary>
internal static partial class DangerOnTheWayContract
{
    // The bread is behind a second roof. Each of the two roads is short enough for most calms, but both together aren't. So she goes as far as the second roof, waits there, and goes on in the next calm.
    // She doesn't go home in between, and not for a prayer either that's hardly worth anything to her yet.
    private static void BetweenTwoRoofs(string directory)
    {
        foreach (bool prays in new[] { false, true })
        foreach (string execution in new[] { "sim", "host" })
        foreach (var (first, last, gust, calm) in new[] { (3, 3, 2, 5), (3, 3, 4, 5), (2, 2, 2, 3) })
        {
            using var land = new Land(Path.Combine(directory, $"between-{prays}-{execution}-{first}{last}{gust}{calm}.sim"), $"home-hut:{first} hut-barn:{last}", pantries: "barn", decay: 1, retention: 5_000, execution: execution, more: "altar-home");
            land.Change("shelter", "home"); land.Change("shelter", "hut"); land.Learn("barn"); land.Danger = "nowhere";
            if (prays) land.Game.AddNeed(new(Me, "faith", 100));
            land.Log.Clear();
            int revision = 0, hungry = 0;
            for (int i = 0; i < 700; i++)
            {
                int at = i % (gust + calm);
                if (at == 0 || at == gust) Gust(land, at == 0 ? 80 : 10, ref revision);
                if (prays && i % 2 == 0 && land.Level("faith") > 0) land.Lose("faith", 1);
                land.To(land.Now + 1);
                if (land.Level("food") == 0) hungry++;
            }
            Require(Meals(land) >= 12 && hungry == 0 && Walks(land) <= Meals(land) * 7, $"A roof halfway, {first} and {last}, gusts of {gust}, calms of {calm}, {execution}, prays: {prays}. {hungry} ticks with nothing left. {Learned(land)}. {land}");
        }
    }

    // She waits at the second roof until it's calm for long enough, because she wants to go on. That's no reason to stay if something else is worth more to her, if it isn't only the storm that keeps her, or if it never gets calm enough for what she wants.
    private static void NotForEverything(string directory)
    {
        foreach (string what in new[] { "waits", "something better", "a fire", "a fire indoors", "always too strong" })
        {
            using var land = new Land(Path.Combine(directory, $"stays-{what.Replace(' ', '-')}.sim"), "home-hut:3 hut-barn:3 hut-cellar:1", pantries: "barn", decay: 1, retention: 5_000, more: what == "a fire indoors" ? "altar-cellar" : "altar-home");
            land.Change("shelter", "home"); land.Change("shelter", "hut"); land.Change("shelter", "cellar"); land.Learn("cellar", "barn"); land.Danger = "nowhere"; land.Game.AddNeed(new(Me, "faith", 100));
            int revision = 0, tick = 0;
            void On(int ticks, int weak = 10) { for (int i = 0; i < ticks; i++, tick++) { if (tick % 7 is 0 or 4) Gust(land, tick % 7 == 0 ? 100 : weak, ref revision); land.To(land.Now + 1); } }
            // At the hut, in the first tick of a gust, and she knows the storm.
            for (int i = 0; i < 900 && !(tick % 7 == 1 && land.Mind is { Place: "hut", Step: null, Storm.Wind.Length: > 8 }); i++) On(1);
            Require(land.Mind is { Place: "hut", Step: null, Storm.Wind.Length: > 8 }, $"Setup, {what}: she waits at the hut. {Learned(land)} {land}");
            land.Lose("food", land.Level("food") - (what == "a fire indoors" ? 100 : 40)); land.Lose("faith", land.Level("faith") - (what is "something better" or "a fire indoors" ? 0 : 95));
            // In the cellar, right next door. She'd never be out in the storm on the way there, so she isn't waiting for calm.
            if (what == "a fire indoors") Require(land.Game.ReportHazard(new("fire", "site", 95, "fire", land.Now, null, 1, "watch", ["cellar"])), "Setup: a fire.");
            if (what == "a fire") Require(land.Game.ReportHazard(new("fire", "site", 95, "fire", land.Now, null, 1, "watch", ["barn"])), "Setup: a fire.");
            long now = land.Now;
            // In the gust the storm is worse than the fire. She only notices the fire once it's calm.
            On(what == "always too strong" ? 80 : what == "a fire" ? 6 : 3, what == "always too strong" ? 60 : 10);
            bool left = land.Log.Any(e => e.Tick >= now && e.Kind is "seek" or "return" && e.SiteId == "hut" && e.Step?.Destination == "home");
            Require(left == (what != "waits"), $"{what}: she {(left ? "goes home" : "stays")}. {Learned(land)} {land}");
        }
        // At home it's different. She can go next door to pray while she waits, because that's no detour from anywhere.
        using var home = new Land(Path.Combine(directory, "stays-next-door.sim"), "home-chapel:1 home-yard:3 yard-barn:3", pantries: "barn", decay: 1, retention: 5_000, more: "altar-chapel");
        home.Change("shelter", "home"); home.Change("shelter", "chapel"); home.Learn("barn", "chapel"); home.Danger = "nowhere"; home.Game.AddNeed(new(Me, "faith", 100)); home.Log.Clear();
        int gusts = 0, least = 100;
        for (int i = 0; i < 500; i++)
        {
            if (i % 7 is 0 or 4) Gust(home, i % 7 == 0 ? 100 : 10, ref gusts);
            if (i % 2 == 0 && home.Level("faith") > 0) home.Lose("faith", 1);
            home.To(home.Now + 1);
            least = Math.Min(least, home.Level("faith"));
        }
        int prayers = home.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "pray");
        Require(prayers >= 5 && least >= 40, $"{prayers} prayers next door, and never less than {least} faith. {Learned(home)} {home}");
    }

    // She only waits there if it can work from there. In both of these it can't: the chapel is farther away than it's ever calm, and from the hut the bread is one tick too far, but not from home. If she waited for that all the same, she'd starve next door to the bread, or one step from home.
    private static void NotForGood(string directory)
    {
        using (var chapel = new Land(Path.Combine(directory, "chapel.sim"), "home-hut:9 hut-cellar:1 hut-yard:3 yard-chapel:3", pantries: "cellar", decay: 1, retention: 5_000, more: "altar-chapel"))
        {
            foreach (string roof in new[] { "home", "hut", "cellar" }) chapel.Change("shelter", roof);
            chapel.Learn("chapel", "cellar"); chapel.Danger = "nowhere";
            chapel.Game.DefineNeed(new("grace", 100, 0, 2)); chapel.Game.DefineAction(new("bow", 1, "altar", 1, 1, [new("grace", 60)])); chapel.Game.AddNeed(new(Me, "grace", 60));
            var (meals, hungry) = Lives(chapel, 1_200, tick => tick % 7 < 4 ? 100 : 10, "grace");
            Require(meals >= 30 && hungry <= 250, $"The bread is next door: {meals} meals, {hungry} ticks with nothing left. {Learned(chapel)}");
        }
        using var near = new Land(Path.Combine(directory, "near.sim"), "home-hut:1 home-barn:2", pantries: "barn", decay: 1, retention: 5_000, execution: "host", more: "altar-hut");
        near.Change("shelter", "home"); near.Change("shelter", "hut"); near.Learn("barn", "hut"); near.Danger = "nowhere"; near.Game.AddNeed(new(Me, "faith", 100));
        var (eats, empty) = Lives(near, 1_200, tick => tick % 7 < 4 ? 100 : 10, "faith");
        Require(eats >= 15 && empty <= 100, $"Home is nearer: {eats} meals, {empty} ticks with nothing left. {Learned(near)}");
    }

    // Goes on with the weather while a need falls by one every other tick. Returns the meals and how long there was nothing left to eat.
    private static (int Meals, int Hungry) Lives(Land land, int ticks, Func<int, int> weather, string need)
    {
        land.Log.Clear();
        int revision = 0, hungry = 0;
        for (int i = 0, last = -1; i < ticks; i++)
        {
            if (weather(i) != last) Gust(land, last = weather(i), ref revision);
            if (i % 2 == 0 && land.Level(need) > 0) land.Lose(need, 1);
            land.To(land.Now + 1);
            if (land.Level("food") == 0) hungry++;
        }
        return (Meals(land), hungry);
    }

    // The same roof halfway for somebody with a goal. Planning for it mustn't bring back the prayer at home that she's just left for later.
    private static void AGoalBehindTheRoof(string directory)
    {
        int all = 0, walks = 0;
        foreach (string execution in new[] { "sim", "host" }) foreach (int seed in new[] { 7, 38 })
        {
            using var land = new Land(Path.Combine(directory, $"behind-{execution}-{seed}.sim"), "home-hut:3 hut-barn:3", pantries: "barn", decay: 1, execution: execution, more: "altar-home");
            land.Change("shelter", "home"); land.Change("shelter", "hut"); land.Learn("barn", "hut"); land.Danger = "nowhere"; land.Game.AddNeed(new(Me, "faith", 100));
            Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 9_000)), "Setup: a goal.");
            var random = new Random(seed);
            int[] weather = [.. Enumerable.Range(0, 1_500).SelectMany(_ => { int gust = random.Next(1, 4), calm = random.Next(1, 5); return Enumerable.Repeat(100, gust).Concat(Enumerable.Repeat(10, calm)); }).Take(1_500)];
            var (meals, hungry) = Lives(land, 1_500, tick => weather[tick], "faith");
            Require(meals >= 22, $"A goal, {execution}, weather {seed}: {meals} meals, {hungry} ticks with nothing left. {Learned(land)}");
            all += hungry; walks += Walks(land);
        }
        // If a plan that begins with a prayer at home counted as a whole, it would be 259 ticks and 1,141 walks.
        Require(all <= 60 && walks <= 900, $"A goal behind the roof: {all} ticks with nothing left in all, {walks} walks.");
    }

    // She has something to bring back, and nothing else to do. So she has to notice by herself when it's calm for long enough.
    private static void WokenInTime(string directory)
    {
        // After three ticks of the long calm the rest is just long enough for the way. A tick later it isn't any more.
        // In the second one no calm was ever long enough, and then the storm gets weaker for good. In the third one a short calm has always come after a long one, and this time it goes on. After three ticks she knows that.
        foreach (var (calms, way, name) in new[] { (new[] { 3, 3, 3, 8 }, 5, "just"), ([1, 1, 1, 1], 3, "weaker"), ([2, 12, 2, 12], 5, "longer") })
        {
            using var land = new Land(Path.Combine(directory, $"woken-{name}.sim"), way == 5 ? "cabin-home:1 home-lane:2 lane-attic:2" : "cabin-home:1 home-lane:1 lane-attic:1", execution: "host");
            land.Change("shelter", "cabin"); land.Learn("attic"); land.Danger = "nowhere";
            land.Game.BindActor(new("house", "house", "institution")); land.Game.BindActor(new("keeper", "keeper", "person")); land.Game.AddNeed(new("keeper", "pay", 100)); land.Game.EnrollActor(new("keeper", "attic"));
            land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, []));
            int revision = 0;
            Gust(land, 50, ref revision); land.To(land.Now + 8);
            void Round() { foreach (int calm in calms) { Blows(land, 2, _ => 50, ref revision); Blows(land, calm, _ => 10, ref revision); } }
            // Jobs at the beginning of a short calm, until one of them doesn't work out.
            for (int i = 0; i < 20 && land.Mind.Storm is not { Losses: > 0 }; i++) { Round(); Blows(land, 2, _ => 50, ref revision); land.Commit("job" + i, 50, "attic"); Blows(land, calms[0], _ => 10, ref revision); }
            foreach (var goal in land.Mind.Goals ?? []) if (goal.Fulfilled == null && goal.Rule.Active != false) land.Game.SetCommitment(goal.Rule with { Revision = goal.Rule.Revision + 1, Active = false });
            for (int i = 0; i < 20 && (i < 5 || land.Mind is not { Place: "cabin", Step: null }); i++) Round();
            Require(land.Mind is { Place: "cabin", Step: null, Storm: { Risky: null, Wind.Length: > 7 } }, $"Setup, {name}: she knows the storm. {Learned(land)} {land}");
            Require(land.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", land.Now, "cabin", "good", land.Now + 1, [new AssetReturnSite("attic")], ["keeper"], Importance: name == "weaker" ? 22 : 50)), "Setup: a loan.");
            long start = land.Now;
            if (name != "just") { Blows(land, 2, _ => 50, ref revision); start = land.Now; Blows(land, 14, _ => 10, ref revision); } else Round();
            var back = land.Log.FirstOrDefault(e => e.Tick >= start && e.SiteId == "attic" && e.Kind is "arrived" && e.ActorId == Me);
            Require(back != null && (name == "just" || back.Tick - start <= (name == "weaker" ? 2 * way + 1 : 3 + way + 1)), $"{name}: there after {back?.Tick - start}. {Learned(land)} {land}");
        }
    }

    // It rains the whole time, as in NotTheRain, and that has never kept her from anything. This time it's a job that she has only been told about, somewhere to lie down, or bread that's gone when she gets there.
    private static void StillNotTheRain(string directory)
    {
        foreach (string what in new[] { "called off, a job", "a fire, a job", "a fire, a bed", "closed, a bed", "gone, the bread", "gone, the desk" }) foreach (string road in new[] { "home", "attic" })
        {
            using var land = new Land(Path.Combine(directory, $"{what.Replace(", ", "-").Replace(' ', '-')}-{road}.sim"), "cabin-home:2 home-attic:3 home-hall:1", pantries: "attic", execution: "host");
            bool bed = what.EndsWith("bed"), told = what.EndsWith("job");
            land.Change("shelter", "cabin"); if (bed) land.Change("shelter", "attic");
            land.Learn("hall"); land.Danger = "nowhere"; if (!told) land.Learn("attic", "cabin");
            int revision = 0;
            Gust(land, 10, ref revision); land.To(land.Now + 14);
            Require(land.Mind is { Place: "cabin", Step: null, Storm: null }, $"Setup, {what}: under her roof. {land}");
            if (told) land.Commit("job", 60, "attic", lead: true);
            else if (bed)
            {
                land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, []));
                land.Game.DefineSustainedActivity(new("nap", 1, "attic", 1, 1, 60, [new("rest", 1)], Importance: 50)); land.Game.AddNeed(new(Me, "rest", 10));
            }
            else if (what.EndsWith("desk")) land.Commit("job", 60, "attic");
            else land.Lose("food", 60);
            for (int i = 0; i < 80 && land.Mind.Step?.Destination != road; i++) land.To(land.Now + 1);
            Require(land.Mind.Step?.Destination == road, $"Setup, {what}: on the road to {road}. {land}");
            if (what.StartsWith("a fire")) Require(land.Game.ReportHazard(new("fire", "site", 90, "fire", land.Now, null, 1, "watch", ["attic"])), "Setup: a fire.");
            else if (what.StartsWith("closed")) land.Game.ReportFacility(new(Me, "attic", "guild", 2, land.Now, false, false, []));
            else if (what.StartsWith("gone")) land.Change("detach", "attic", what.EndsWith("bread") ? "bread-attic" : "desk-attic");
            else Require(land.Game.SetCommitment(land.Mind.Goals!.Single(g => g.Rule.GoalId == "job").Rule with { Revision = 2, Active = false }), "Setup: called off.");
            land.To(land.Now + 14);
            Require(land.Mind.Storm == null, $"{what}, on the road to {road}: {Learned(land)}. {land}");
        }
    }

    // Somebody who has never promised anything, so nothing is reported about what they've chosen. It rains weakly the whole time. The bread is gone when she gets there, or there's a fire, even in the middle of a meal. If it's a real storm, that's what she remembers.
    private static void NeverPromised(string directory)
    {
        foreach (string execution in new[] { "sim", "host" }) foreach (string what in new[] { "nothing", "a fire", "a fire at table", "gone", "a storm" })
        {
            using var game = EngineSession.Connect(new(1, "rain", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" }, Path.Combine(directory, $"promised-{execution}-{what.Replace(' ', '-')}.sim"));
            game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("eat", 1, "bread", 1, what == "a fire at table" ? 8 : 1, [new("food", 60)])); game.SupplyTarget(new("bread", "bread", 900, 1));
            game.SetupAutonomy(new([new("home", ["road"], []), new("road", ["home", "attic"], []), new("attic", ["road"], ["bread"])], Execution: execution, Retention: 5_000));
            int map = 0;
            game.ReviseHabitat(new(++map, "shelter", "home"));
            foreach (var (from, to, ticks) in new[] { ("home", "road", 2), ("road", "home", 2), ("road", "attic", 3), ("attic", "road", 3) }) game.ReviseHabitat(new(++map, "connect", from, to, ticks));
            game.BindActor(new(Me, Me, "person")); game.AddNeed(new(Me, "food", 60)); game.EnrollActor(new(Me, "home"));
            Mind Mind() => game.ReadAutonomy(new(Me)).Actor!;
            long Now() => game.ReadAutonomy(new()).Tick;
            void To(long until)
            {
                while (Now() < until)
                {
                    game.AdvanceAutonomy(new(Now() + 1, 512, game.ReadAutonomy(new()).Batch + 1));
                    if (Mind() is { Waiting: true, Step: { } step }) game.RespondAutonomy(new(Me, step.Token, true));
                }
            }
            bool Until(Func<Mind, bool> there) { for (int i = 0; i < 400 && !there(Mind()); i++) To(Now() + 1); return there(Mind()); }
            To(100);
            Require(Until(m => m is { Place: "home", Step: null }), $"Setup, {what}: at home.");
            game.ReportHazard(new("rain", "global", 10, "rain", Now(), Now() + 5_000, 1, "watch"));
            Require(Until(m => what == "a fire at table" ? m.Step?.ActionId == "eat" : m.Step?.Destination == "attic") && Mind().Goals == null, $"Setup, {what}: on the way.");
            if (what.StartsWith("a fire")) game.ReportHazard(new("fire", "site", 95, "fire", Now(), null, 1, "watch", ["attic"]));
            if (what == "gone") game.ReviseHabitat(new(++map, "detach", "attic", "bread"));
            if (what == "a storm") game.ReportHazard(new("rain", "global", 100, "rain", Now(), Now() + 5_000, 2, "watch"));
            To(Now() + 16);
            Require(what == "a storm" == (Mind().Storm != null), $"{execution}, {what}: {JsonSerializer.Serialize(Mind().Storm)}");
        }
    }

    // She cooks under her roof before she goes, for a goal. That takes ten ticks, and they don't belong to the time that it has to be calm for. If they did, nearly every trip would look too long to her.
    private static void CooksForAGoal(string directory)
    {
        var random = new Random(7);
        using var land = new Land(Path.Combine(directory, "goal.sim"), "cabin-home:2 home-barn:1", pantries: "", decay: 1, more: "sofa-cabin counter-barn");
        land.Change("shelter", "cabin"); land.Learn("cabin", "barn");
        land.Game.DefineAction(new("cook", 1, "sofa", 1, 10, [new("tea", 10)], Cost: 50)); land.Game.DefineAction(new("dine", 1, "counter", 1, 1, [new("tea", -10), new("food", 60)]));
        land.Game.AddNeed(new(Me, "tea", 0));
        Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 5_000)), "Setup: a goal.");
        land.Log.Clear();
        int revision = 0;
        for (long end = land.Now + 1_500; land.Now < end;) { Blows(land, random.Next(1, 4), _ => 80, ref revision); Blows(land, random.Next(4, 8), _ => 10, ref revision); }
        int dines = land.Log.Count(e => e.Kind == "act" && e.Step?.ActionId == "dine");
        Require(dines >= 28 && land.Mind.Storm is { Wins: var wins, Losses: var losses } && wins >= losses, $"She eats {dines} times. {Learned(land)}");
    }

    // Most calms are far too short, and now and then there's a long one. By the last calms alone she'd never go, however hungry she is. So she tries it, and when a gust has caught her and the long calm comes, she turns around instead of walking home in it.
    private static void FewLongCalms(string directory)
    {
        foreach (var (execution, shorts, least, most) in new[] { ("sim", 2, 25, 40), ("sim", 4, 30, 60), ("sim", 5, 28, 90), ("host", 3, 30, 15), ("host", 4, 30, 30), ("host", 6, 25, 300) })
        {
            using var land = new Land(Path.Combine(directory, $"few-{execution}-{shorts}.sim"), "cabin-home:3 home-barn:3", pantries: "barn", decay: 1, retention: 5_000, execution: execution);
            land.Change("shelter", "cabin"); land.Learn("barn"); land.Danger = "nowhere"; land.Log.Clear();
            int revision = 0, hungry = 0;
            for (int n = 0, i = 0; i < 1_800; n++)
                foreach (var (severity, ticks) in new[] { (80, 4), (10, n % (shorts + 1) == shorts ? 9 : 3) })
                {
                    Gust(land, severity, ref revision);
                    for (int k = 0; k < ticks && i < 1_800; k++, i++) { land.To(land.Now + 1); if (land.Level("food") == 0) hungry++; }
                }
            Require(Meals(land) >= least && hungry <= most, $"{shorts} short calms and a long one, {execution}: {hungry} ticks with nothing left. {Learned(land)}");
        }
    }

    // Short, short, long, and the same again. Every short one looks like the others, so by the last one alone they'd often set off in the wrong one, each time. But after two rounds they know the pattern. If it only comes once, that's no pattern yet.
    private static void KnowsThePattern(string directory)
    {
        int n = 0;
        foreach (var (execution, way, gust, calms) in new (string, int, int, int[])[] { ("sim", 2, 4, [2, 2, 5]), ("sim", 3, 2, [2, 2, 7]), ("sim", 4, 4, [2, 2, 2, 9]), ("host", 3, 2, [2, 2, 7]), ("host", 4, 5, [2, 2, 2, 9]) })
        {
            using var land = new Land(Path.Combine(directory, $"pattern-{n++}.sim"), $"cabin-home:{way} home-barn:{way}", pantries: "barn", decay: 1, retention: 5_000, execution: execution);
            land.Change("shelter", "cabin"); land.Learn("barn"); land.Danger = "nowhere"; land.Log.Clear();
            int revision = 0, hungry = 0;
            for (int i = 0, at = 0; i < 1_500; at++)
                foreach (var (severity, ticks) in new[] { (80, gust), (10, calms[at % calms.Length]) })
                {
                    Gust(land, severity, ref revision);
                    for (int k = 0; k < ticks && i < 1_500; k++, i++) { land.To(land.Now + 1); if (land.Level("food") == 0) hungry++; }
                }
            Require(Meals(land) >= 24 && hungry <= 60 && Walks(land) <= Meals(land) * 5, $"{execution}, calms of {string.Join(", ", calms)}: {hungry} ticks with nothing left. {Learned(land)}");
        }
    }

    // Each time somebody turns around while they flee under a roof, they know where they're going, and it counts how it went. They don't do it in a gust, nor for a place that's on fire. It's the same if they want to do two things in a row.
    private static void TurnsAround(string directory)
    {
        foreach (var (what, roads, roofs, things) in new[]
        {
            ("bread", "cabin-home:3 home-barn:3", "cabin", ""), ("bread, and a toy on the way", "cabin-lane:2 lane-home:2 home-barn:2", "cabin", "toy-home"),
            ("something hot", "cabin-lane:2 lane-home:2 home-barn:3", "cabin", "leaf-home counter-barn"), ("something hot, for a goal", "cabin-lane:2 lane-home:2 home-barn:3", "cabin", "leaf-home counter-barn")
        })
        {
            using var land = new Land(Path.Combine(directory, $"turns-{what.Length}.sim"), roads, pantries: things.Contains("counter") ? "" : "barn", decay: 1, retention: 5_000, more: things);
            foreach (string roof in roofs.Split(' ')) land.Change("shelter", roof);
            land.Danger = "nowhere";
            if (things.Contains("toy")) land.Game.AddNeed(new(Me, "joy", 100));
            if (things.Contains("counter"))
            {
                land.Game.DefineNeed(new("heat", 10, 1)); land.Game.AddNeed(new(Me, "heat", 0));
                land.Game.DefineAction(new("boil", 1, "leaf", 1, 1, [new("heat", 10)], Cost: 50)); land.Game.DefineAction(new("dine", 1, "counter", 1, 1, [new("heat", -5), new("food", 60)]));
            }
            land.Learn("barn");
            if (what.EndsWith("goal", StringComparison.Ordinal)) Require(land.Game.SetAmbition(new(Me, "food", 1, land.Now + 9_000)), "Setup: a goal.");
            var random = new Random(5);
            int revision = 0, turned = 0, fire = 0;
            long burns = land.Now + 2_400;
            for (long end = land.Now + 3_000; land.Now < end;)
                foreach (var (severity, ticks) in new[] { (80, random.Next(2, 6)), (10, random.Next(2, 12)) })
                {
                    Gust(land, severity, ref revision);
                    long since = land.Now;
                    for (int k = 0; k < ticks; k++)
                    {
                        // A two-meal Importance=2 ambition reaches 2*100^2 + (10^2 - 5^2) - 113 = 19,962 > fire 90 (18,000) even on unmodified v6; previously #644's boil loop masked it.
                        if (land.Now == burns) land.Game.ReportHazard(new("fire", "site", what.EndsWith("goal", StringComparison.Ordinal) ? 100 : 90, "fire", burns, burns + 5_000, ++fire, "watch", ["barn"]));
                        int seen = land.Log.Count;
                        long fledFrom = land.Mind.Shelter?.Worth ?? 0;
                        // Once the bread is on fire, she still goes out to play.
                        if (things.Contains("toy") && land.Level("joy") > (land.Now < burns ? 50 : 20)) land.Lose("joy", 1);
                        land.To(land.Now + 1);
                        LifeEvent[] news = [.. land.Log.Skip(seen)];
                        Require(!news.Any(e => e.Kind == "arrived" && e.SiteId == "barn" && e.Tick > burns + 12), $"{what}: she goes into the fire. {land}");
                        Require(!news.Any(e => e is { Kind: "act", Step.ActionId: "play" } && severity == 80 && e.Tick > since), $"{what}: she stops to play in a gust. {land}");
                        int fled = Array.FindIndex(news, e => e is { Kind: "arrived", Step.Purpose: "shelter" });
                        if (fled < 0 || news.Skip(fled).FirstOrDefault(e => e is { Kind: "seek", Step.NextAction: not null }) is not { } turns || roofs.Contains(turns.SiteId!) || turns.Step!.Worth > fledFrom) continue;
                        // What's worth more to her than what she fled from she'd have done anyway.
                        turned++;
                        Require(severity == 10 || turns.Tick == since, $"{what}: she turns around in a gust at {turns.Tick}. {land}");
                        Require(land.Mind.Storm?.Risky != null, $"{what}: she turns around at {turns.SiteId} at {turns.Tick}, and it isn't written down. {JsonSerializer.Serialize(turns)} {Learned(land)}");
                    }
                }
            Require(turned >= 5, $"{what}: she turns around {turned} times. {Learned(land)}");
        }
    }

    // Each time she flees, the bread catches fire. By the time it's calm again she knows that, and doesn't turn around for it.
    private static void NotIntoTheFire(string directory)
    {
        foreach (string execution in new[] { "sim", "host" }) foreach (int longer in new[] { 9, 11, 13 }) foreach (int shorter in new[] { 3, 4, 5 })
        {
            using var land = new Land(Path.Combine(directory, $"into-{execution}-{longer}-{shorter}.sim"), "home-lane:3 lane-barn:3", pantries: "barn", decay: 1, execution: execution);
            land.Danger = "nowhere"; land.Change("shelter", "home"); land.Learn("barn");
            int fires = 0, revision = 0;
            long since = 0, until = 0;
            for (int i = 0; i < 900; i++)
            {
                int at = i % (longer + shorter + 4);
                if (at == 0 || at == longer + 2) Gust(land, 80, ref revision);
                if (at == 2 || at == longer + 4) Gust(land, 10, ref revision);
                if (land.Now >= until && land.Mind.Step?.Purpose == "shelter")
                    Require(land.Game.ReportHazard(new("fire", "site", 90, "fire", since = land.Now, until = land.Now + 40, ++fires, "watch", ["barn"])), "Setup: a fire.");
                int seen = land.Log.Count;
                land.To(land.Now + 1);
                // Whoever was already on the last road can't turn around any more.
                Require(!land.Log.Skip(seen).Any(e => e.Kind == "arrived" && e.SiteId == "barn" && e.Tick > since + 3 && e.Tick < until), $"{execution}, calms of {longer} and {shorter}: she goes into the fire. {land}");
            }
            Require(fires >= 5 && Meals(land) >= 5, $"Setup, {execution}, calms of {longer} and {shorter}: {fires} fires. {Learned(land)}");
        }
    }

    // It hardly ever works: the way is longer than any calm, there's no roof on it, and the wind is different each time. After many failures only one thing makes her try again: she has forgotten the wind in which it failed.
    private static void OnlyOnceForgotten(string directory)
    {
        int tries = 0;
        string said = "";
        foreach (int seed in new[] { 3, 4, 5, 6 })
        {
            using var land = new Land(Path.Combine(directory, $"forgotten-{seed}.sim"), "cabin-home:1 home-lane:1 lane-yard:1 yard-path:1 path-field:1 field-wood:1 wood-hill:1 hill-barn:1", pantries: "barn", decay: 1, retention: 5_000);
            land.Change("shelter", "cabin"); land.Learn("barn"); land.Danger = "nowhere";
            var random = new Random(seed);
            int revision = 0;
            for (int i = 0; i < 260; i++)
            {
                foreach (var (severity, ticks) in new[] { (100, random.Next(1, 4)), (10, random.Next(1, 5)) })
                {
                    Gust(land, severity, ref revision);
                    for (int k = 0; k < ticks; k++)
                    {
                        var before = land.Mind.Storm;
                        bool home = land.Mind.Place == "cabin";
                        land.To(land.Now + 1);
                        // Whoever turns around on the way back hasn't set off again. And a meal is worth 16,000 at most, and going out in the calm has to be worth 2,000. So with this many failures for each success it isn't worth it by how it went.
                        if (!home || before is not { Losses: >= 18, Risky: null, FailedAt: { } failed } || before.Losses < 15 * before.Wins + 14 || land.Mind.Storm?.Risky == null) continue;
                        tries++;
                        Require(failed < before.Since - before.Wind.Sum(g => (long)g.Ticks), $"Seed {seed}: it failed at {failed}, she remembers the wind since {before.Since - before.Wind.Sum(g => (long)g.Ticks)}, and she tries again for {land.Mind.Choice?.Value}. {Learned(land)}");
                    }
                }
            }
            said += Learned(land)[..70] + $" W{land.Mind.Storm?.Wins} L{land.Mind.Storm?.Losses} failed {land.Mind.Storm?.FailedAt} now {land.Now}; ";
        }
        Require(tries >= 4, $"She tries again {tries} times. {said}");
    }
}
