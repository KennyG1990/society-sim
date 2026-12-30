#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>Free time somewhere else ends in time for what people have promised.</summary>
internal static class FreeTimeAndPromisesContract
{
    private const string Ada = "ada", Ben = "ben";

    internal static void Check(string directory)
    {
        foreach (var scene in new[] { BackInTime, OutOfReach, FirstLook, OneOfTwo, GivenUpAnyway, OnTheWay, LongWayBack, TurnsRound, NothingIsLost }) scene(directory);
        Console.WriteLine("PASS: free time ends in time for what they've promised");
    }

    private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

    /// <summary>Ben lives at home and can play there. On the square there's Ada, and he can wash.</summary>
    private static EngineSession Village(string slot, string act, int dwell, int far = 3, bool mid = false)
    {
        var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = "exact" }, slot);
        game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("toy", 100_000)); game.DefineResource(new("water", 100_000));
        game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)])); game.DefineAction(new("wash", 1, "water", 1, 2, [new("fun", 1)]) { Discretionary = true }); game.DefineAction(new("bathe", 1, "water", 1, 1, [new("fun", 1)]));
        game.SupplyTarget(new("game", "toy", 90_000, 1)); game.SupplyTarget(new("tub", "water", 90_000, 1));
        game.SetupAutonomy(new([new("home", [mid ? "mid" : "square"], ["game"]), new("square", [mid ? "mid" : "home"], ["tub"]) { Tags = ["plaza"] }, .. mid ? new Site[] { new("mid", ["home", "square"], []) } : []], Retention: 5_000));
        int map = 0; foreach (var (a, b) in mid ? new[] { ("home", "mid"), ("mid", "square") } : [("home", "square")]) { game.ReviseHabitat(new(++map, "connect", a, b, far)); game.ReviseHabitat(new(++map, "connect", b, a, far)); }
        foreach (var (who, home) in new[] { (Ada, "square"), (Ben, "square") }) { game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "fun", 100)); }
        game.EnrollActor(new(Ada, "square"));
        game.EnrollActor(new(Ben, "home") { Discretionary = new(true, Cooldown: mid ? 0 : 4, SocialWeight: act == "visit" ? 100 : 0, GatheringWeight: act == "gather" ? 100 : 0, SelfMaintenanceWeight: act == "wash" ? 100 : 0, DwellTicks: dwell, GatheringTags: ["plaza"], AllowExplore: true) });
        return game;
    }

    /// <summary>Ben lives at home and has nothing to do. The square is three ticks away, and Ada is there. He's promised to play at home at some point.</summary>
    private static (string[] Ways, long[] Played) Lives(string slot, string act, int start, int end, int dwell, long? told = 0, int length = 60, int far = 3, bool mid = false, bool second = false)
    {
        using var game = Village(slot, act, dwell, far, mid);
        void Promise() => Require(game.SetCommitment(new(Ben, "play", "guild", 1, "play", start, end, 50, "game")), "Setup: a promise.");
        // First he looks around, so he knows the square and that Ada is there.
        if (told == 0) Promise();
        // By then he knows the square, and he goes there again afterwards.
        if (mid) Require(game.SetCommitment(new(Ben, "early", "guild", 1, "play", 30, 31, 50, "game")), "Setup: something at home.");
        // Something that is worth more, on the square, one tick after the other one.
        if (second) Require(game.SetCommitment(new(Ben, "other", "guild", 1, "bathe", start + 1, end + 1, 90, "tub")), "Setup: another promise.");
        var ways = new List<string>(); var played = new List<long>(); long batch = 0; string last = "";
        for (long t = 1; t <= length; t++)
        {
            var step = game.AdvanceAutonomy(new(t, 512, ++batch));
            played.AddRange(step.Events.Where(e => e is { ActorId: Ben, Kind: "completed", Step.ActionId: "play" }).Select(e => e.Tick));
            var ben = game.ReadAutonomy(new(Ben)).Actor!;
            string at = ben.Step is { ActionId: null } way ? $"{ben.Place}>{way.Destination}" : ben.Step is { } doing ? $"{ben.Place} {doing.ActionId}" : ben.Place;
            if (at != last) ways.Add($"{t} {at}");
            last = at;
            if (told == t) Promise();
            if (second && t == start - 1) { var active = game.DiscretionaryStatus(new(Ben)).Actors.Single().Active; ways.Add($"free time: {active?.Kind} until {active?.DwellUntil}"); }
        }
        return ([.. ways], [.. played]);
    }

    // He sets off so that he's back when it opens, and then he goes out again. He doesn't go there for less time than he needs there.
    private static void BackInTime(string directory)
    {
        foreach (string act in new[] { "visit", "gather", "wash" })
            foreach (var (start, end) in new[] { (30, 31), (30, 34), (31, 32), (17, 18), (14, 15), (13, 14), (12, 13) })
            {
                var (ways, played) = Lives(Path.Combine(directory, $"{act}-{start}-{end}.sim"), act, start, end, 20);
                // The way there, two ticks to wash or one tick with the others, and the way back.
                bool goes = start >= (act == "wash" ? 14 : 13);
                string[] before = [.. ways.TakeWhile(w => int.Parse(w.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture) < start)];
                Require(played.SequenceEqual([start + 1L]) && ways.Contains($"{start + 1} home>square") && before.Contains("6 home>square") == goes && !before.Any(w => w.EndsWith("square>home", StringComparison.Ordinal) && before.Contains($"{int.Parse(w.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture) - 3} home>square") && !w.StartsWith("3 ", StringComparison.Ordinal)),
                    $"{act} {start}-{end}: played {string.Join(" ", played)}, {string.Join(", ", ways)}");
            }
    }

    // What he can't keep anyway doesn't call him away. The square is eight ticks from home, and he comes there at tick 8. At tick 12 he's told to be at home at 19, and he stays until then.
    private static void OutOfReach(string directory)
    {
        foreach (string act in new[] { "visit", "gather" })
        {
            var (ways, played) = Lives(Path.Combine(directory, $"late-{act}.sim"), act, 19, 20, 20, told: 12, far: 8);
            Require(played.Length == 0 && ways.Skip(1).Take(2).SequenceEqual(["8 square", "19 square>home"]), $"{act}: {string.Join(", ", ways)}");
        }
    }

    // He's never been on the square and would like to look around. He only goes if he'd be back in time the same way.
    private static void FirstLook(string directory)
    {
        foreach (var (start, goes) in new[] { (5, false), (6, true) })
        {
            var (ways, played) = Lives(Path.Combine(directory, $"look-{start}.sim"), "gather", start, start + 1, 5);
            Require(played.SequenceEqual([start + 1L]) && ways.Contains("1 home>square") == goes, $"{start}: played {string.Join(" ", played)}, {string.Join(", ", ways)}");
        }
    }

    // The promise at home and the one on the square don't go together, and the one on the square is worth more. Until then he goes on with what he's doing on the square.
    private static void OneOfTwo(string directory)
    {
        var (ways, played) = Lives(Path.Combine(directory, "two.sim"), "gather", 27, 28, 30, second: true);
        Require(played.Length == 0 && ways.Contains("free time: gathering until 27") && ways.Contains("28 square bathe"), $"{string.Join(", ", ways)}");
    }

    // Three promises. The one on the square doesn't go together with the last one, which is worth most, so he gives it up. That's no reason to miss the first one as well.
    private static void GivenUpAnyway(string directory)
    {
        foreach (int importance in new[] { 40, 60, 80 })
            foreach (string act in new[] { "visit", "gather" })
            {
                using var game = Village(Path.Combine(directory, $"three-{act}-{importance}.sim"), act, 32);
                foreach (var (name, what, target, start, much) in new[] { ("first", "play", "game", 30, 50), ("square", "bathe", "tub", 31, importance), ("last", "play", "game", 33, 90) })
                    Require(game.SetCommitment(new(Ben, name, "guild", 1, what, start, start + 1, much, target)), "Setup: three promises.");
                var done = new List<string>(); long batch = 0; bool away = false;
                for (long t = 1; t <= 40; t++)
                {
                    done.AddRange(game.AdvanceAutonomy(new(t, 512, ++batch)).Events.Where(e => e is { ActorId: Ben, Kind: "completed", Step.ActionId: not null }).Select(e => $"{e.Step!.ActionId}@{e.Tick}"));
                    away |= t == 20 && game.ReadAutonomy(new(Ben)).Actor!.Place == "square";
                }
                Require(away && done.SequenceEqual(["play@31", "play@34"]), $"{act}, {importance}: on the square {away}, {string.Join(" ", done)}");
            }
    }

    // As before, but home is three places away, and something he can't keep opens while he's on his way. That ends his free time, but he goes on.
    private static void OnTheWay(string directory)
    {
        foreach (bool free in new[] { true, false }) foreach (int other in new[] { 0, 33, 34, 35, 36, 37, 38, 39 })
        {
            using var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = "exact" }, Path.Combine(directory, $"way-{free}-{other}.sim"));
            game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("toy", 100_000));
            foreach (string what in new[] { "play", "sing", "swim" }) game.DefineAction(new(what, 1, "toy", 1, 1, [new("fun", 1)]));
            string[] row = ["home", "m1", "m2", "square"]; foreach (string at in row) game.SupplyTarget(new($"toy-{at}", "toy", 90_000, 1));
            game.SetupAutonomy(new([.. row.Select((at, i) => new Site(at, [.. row.Where((_, k) => Math.Abs(k - i) == 1)], [$"toy-{at}"]) { Tags = at == "square" ? ["plaza"] : null })], Retention: 5_000));
            int map = 0; for (int i = 0; i < 3; i++) { game.ReviseHabitat(new(++map, "connect", row[i], row[i + 1], 3)); game.ReviseHabitat(new(++map, "connect", row[i + 1], row[i], 3)); }
            game.BindActor(new(Ben, Ben, "person")); game.AddNeed(new(Ben, "fun", 100));
            game.EnrollActor(new(Ben, "home") { Discretionary = new(free, Cooldown: 0, DwellTicks: 32, SocialWeight: 0, GatheringWeight: 100, SelfMaintenanceWeight: 0, GatheringTags: ["plaza"]) });
            // He's at the square until 10, and then in his free time.
            void Promise(string name, string what, string at, int start, int end, int much) => Require(game.SetCommitment(new(Ben, name, "guild", 1, what, start, end, much, $"toy-{at}")), "Setup: a promise.");
            Promise("tour", "play", "square", 1, 20, 90); Promise("first", "sing", "home", 41, 42, 50); Promise("middle", "swim", "m2", 42, 43, 60); Promise("last", "sing", "home", 44, 45, 90);
            var done = new List<string>(); long batch = 0;
            for (long t = 1; t <= 50; t++)
            {
                done.AddRange(game.AdvanceAutonomy(new(t, 512, ++batch)).Events.Where(e => e is { Kind: "completed", Step.ActionId: not null }).Select(e => $"{e.Step!.ActionId}@{e.Tick}"));
                // He leaves the square at 32 and is at home at 41. He hears of the other one just before.
                if (t == 31 && other > 0) Promise("late", "swim", "home", other, other + 1, 10);
            }
            Require(done.Contains("sing@42") && done.Contains("sing@45"), $"Free time {free}, another one at {other}: {string.Join(" ", done)}");
        }
    }

    // To the place in the middle it's one tick, and back it's nine. He's walked both. One tick behind it there's a place he's never seen.
    private static void LongWayBack(string directory)
    {
        foreach (var (start, goes) in new[] { (44, false), (48, false), (50, false), (51, true) })
        {
            using var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = "exact" }, Path.Combine(directory, $"back-{start}.sim"));
            game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("toy", 100_000)); game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)])); game.SupplyTarget(new("game", "toy", 90_000, 1)); game.SupplyTarget(new("ball", "toy", 90_000, 1));
            game.SetupAutonomy(new([new("home", ["mid"], ["game"]), new("mid", ["home", "far"], ["ball"]), new("far", ["mid"], [])], Retention: 5_000));
            int map = 0; foreach (var (from, to, ticks) in new[] { ("home", "mid", 1), ("mid", "home", 9), ("mid", "far", 1), ("far", "mid", 1) }) game.ReviseHabitat(new(++map, "connect", from, to, ticks));
            game.BindActor(new(Ben, Ben, "person")); game.AddNeed(new(Ben, "fun", 100));
            game.EnrollActor(new(Ben, "home")); game.SetCommitment(new(Ben, "look", "guild", 1, "play", 5, 10, 50, "ball"));
            long batch = 0; bool left = false; var played = new List<long>();
            for (long t = 1; t <= 70; t++)
            {
                played.AddRange(game.AdvanceAutonomy(new(t, 512, ++batch)).Events.Where(e => e is { Kind: "completed", Step.ActionId: "play" } && e.Tick > 40).Select(e => e.Tick));
                var ben = game.ReadAutonomy(new(Ben)).Actor!;
                // From tick 40 on he has free time.
                if (t == 39) { Require(ben is { Place: "home", Step: null }, "Setup: he's at home."); Require(game.SetCommitment(new(Ben, "play", "guild", 1, "play", start, start + 1, 50, "game")), "Setup: a promise."); Require(game.SetDiscretionaryPolicy(new(Ben, 1, new(true, Cooldown: 0, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 0, AllowExplore: true))), "Setup: free time."); }
                left |= t >= 40 && t < start && (ben.Place != "home" || ben.Step is { ActionId: null });
            }
            Require(left == goes && played.SequenceEqual([start + 1L]), $"{start}: he goes {left}, played {string.Join(" ", played)}");
        }
    }

    // The square is behind another place. He's on his way there when he's told to be at home soon, so he turns round halfway.
    private static void TurnsRound(string directory)
    {
        foreach (string act in new[] { "visit", "gather", "wash" })
        {
            string[] free = Lives(Path.Combine(directory, $"on-{act}.sim"), act, 0, 0, 5, told: null, mid: true, length: 90).Ways;
            int i = Enumerable.Range(1, free.Length - 2).First(k => free[k].EndsWith(" home>mid", StringComparison.Ordinal) && free[k + 1].EndsWith(" mid>square", StringComparison.Ordinal) && free[..k].Contains("30 home play"));
            int left = int.Parse(free[i].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
            foreach (var (wait, on) in new[] { (8, false), (10, false), (11, false), (20, true) })
            {
                var (ways, played) = Lives(Path.Combine(directory, $"turn-{act}-{wait}.sim"), act, left + wait, left + wait + 1, 5, told: left + 1, mid: true, length: 90);
                Require(played.SequenceEqual([31L, left + wait + 1L]) && ways.Any(w => w.EndsWith(on ? " mid>square" : " mid>home", StringComparison.Ordinal) && w.StartsWith($"{left + 3} ", StringComparison.Ordinal)), $"{act}, {wait} ticks after {left}: played {string.Join(" ", played)}, {string.Join(", ", ways)} instead of {string.Join(", ", free)}");
            }
        }
    }

    // One person, five places in a row or a ring, up to six promises, single ones and ones that come again. The same life with and without free time: they keep at least as many, and none is lost only because of it.
    private static void NothingIsLost(string directory)
    {
        int kept = 0, too = 0, trips = 0; var lost = new List<string>();
        // FREETIME=1-3000 tries other ones.
        int[] seeds = [.. Enumerable.Range(1, 40)];
        if (Environment.GetEnvironmentVariable("FREETIME")?.Split('-') is [var from, var to]) seeds = [.. Enumerable.Range(int.Parse(from, System.Globalization.CultureInfo.InvariantCulture), int.Parse(to, System.Globalization.CultureInfo.InvariantCulture) - int.Parse(from, System.Globalization.CultureInfo.InvariantCulture) + 1)];
        Parallel.ForEach(seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var (without, _) = Life(directory, seed, false);
            var (with, went) = Life(directory, seed, true);
            lock (lost) { kept += without.Count; too += with.Count; trips += went; if (with.Count < without.Count) lost.AddRange(without.Where(k => !with.Contains(k)).Select(k => $"{seed}: {k}")); }
        });
        Require(lost.Count == 0 && kept > seeds.Length && trips > seeds.Length, $"{kept} kept without free time, {too} with it, {trips} trips in free time. Lost to it: {string.Join(", ", lost.Order(StringComparer.Ordinal))}");
    }

    private static (HashSet<string> Kept, int Trips) Life(string directory, int seed, bool free)
    {
        var dice = new Random(seed);
        using var game = EngineSession.Connect(new(1, "camp", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]) { Judgment = "exact" }, Path.Combine(directory, $"life-{seed}-{free}.sim"));
        game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("toy", 1_000_000));
        string[] places = ["home", "p1", "p2", "p3", "p4"]; bool ring = dice.Next(2) == 0;
        int[] lasts = [.. Enumerable.Range(0, 4).Select(_ => dice.Next(1, 6))];
        for (int i = 0; i < 4; i++) game.DefineAction(new($"do{i}", 1, "toy", 1, lasts[i], [new("fun", 1)]));
        game.DefineAction(new("wash", 1, "toy", 1, dice.Next(1, 6), [new("fun", 1)]) { Discretionary = true });
        foreach (string at in places) game.SupplyTarget(new($"toy-{at}", "toy", 900_000, 1));
        string[] Next(int i) => [.. new[] { i - 1, i + 1 }.Select(k => ring ? (k + 5) % 5 : k).Where(k => k is >= 0 and < 5).Select(k => places[k]).Order(StringComparer.Ordinal)];
        game.SetupAutonomy(new([.. places.Select((at, i) => new Site(at, Next(i), [$"toy-{at}"]) { Tags = dice.Next(2) == 0 ? ["plaza"] : null })], Retention: 5_000));
        int map = 0; for (int i = 0; i < 5; i++) foreach (string to in Next(i)) game.ReviseHabitat(new(++map, "connect", places[i], to, dice.Next(1, 6)));
        foreach (var (who, home) in new[] { (Ada, places[dice.Next(5)]), (Ben, "home") }) { game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "fun", 100)); if (who == Ada) game.EnrollActor(new(who, home)); }
        int Weight() => dice.Next(3) == 0 ? 0 : dice.Next(20, 200);
        var policy = new DiscretionaryPolicy(free, Cooldown: dice.Next(0, 6), DwellTicks: dice.Next(1, 33), SocialWeight: Weight(), GatheringWeight: Weight(), SelfMaintenanceWeight: Weight(), GatheringTags: ["plaza"], AllowExplore: dice.Next(2) == 0);
        game.EnrollActor(new(Ben, "home") { Discretionary = policy });
        // First he does something at each of them, so he knows them all.
        for (int i = 0; i < 5; i++) game.SetCommitment(new(Ben, $"tour{i}", "guild", 1, "do0", 1 + i * 40, 40 + i * 40, 90, $"toy-{places[i]}"));
        for (int i = dice.Next(1, 7); i > 0; i--)
        {
            int what = dice.Next(4), start = dice.Next(200, 420), period = dice.Next(3) == 0 ? dice.Next(40, 120) : 0;
            int end = start + lasts[what] + (dice.Next(2) == 0 ? 0 : dice.Next(1, 30));
            if (period > 0 && end - start > period) period = 0;
            game.SetCommitment(new(Ben, $"goal{i}", "guild", 1, $"do{what}", start, end, dice.Next(10, 100), $"toy-{places[dice.Next(5)]}", period));
        }
        var kept = new HashSet<string>(StringComparer.Ordinal); int trips = 0; long batch = 0; string? on = null;
        for (long t = 1; t <= 500; t++)
        {
            var step = game.AdvanceAutonomy(new(t, 512, ++batch));
            foreach (var e in step.Events.Where(e => e is { ActorId: Ben, Kind: "completed", Step.ActionId: not null } && e.Tick > 200))
                if (game.ReadAutonomy(new(Ben)).Actor is { } ben && e.Step!.ActionId!.StartsWith("do", StringComparison.Ordinal)) kept.Add($"{e.Step.ActionId}@{e.SiteId}#{kept.Count(k => k.StartsWith($"{e.Step.ActionId}@{e.SiteId}#", StringComparison.Ordinal))}");
            string? now = game.ReadAutonomy(new(Ben)).Actor!.Step is { Purpose: "discretionary" } way ? way.Token : null;
            if (now != null && now != on) trips++;
            on = now;
        }
        return (kept, trips);
    }
}
