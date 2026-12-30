#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>A hundred butterflies in a hundred gardens. Nobody has told them what food is, and in each garden it's something else (docs/finding-out.md).</summary>
internal static class GardensContract
{
    private static readonly string[] Colors = ["red", "blue", "white", "yellow", "grey", "green"], Shapes = ["cup", "ball", "flat", "spike"];

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    internal static void Check(string directory)
    {
        var all = Fly(true, 100, 0, 5_000); var knowing = Fly(false, 100, 0, 5_000); var there = all.Where(g => g.There).ToArray(); int lived = there.Count(g => g.Died == 0), lives = knowing.Count(g => g.There && g.Died == 0);
        // Nearly as many as of those that know everything from the start.
        Require(lived >= there.Length * 9 / 10 && lives - lived <= 8, $"{lived} of {there.Length} find something to live on. Of those who know it all, it's {lives}.");
        Require(all.Where(g => !g.There).All(g => g.Died > 0), "Where there's nothing to eat, nobody lives.");
        int[] wrong = [.. there.Where(g => g.Died == 0).Select(g => g.Tastes.TakeWhile(t => t.Gives <= 0).Count()).Order()]; Require(wrong[wrong.Length / 2] is >= 2 and <= 6 && wrong[^1] is >= 6 and <= 11 && wrong[0] == 0, $"Wrong tries before the first good one: {string.Join(" ", wrong)}");
        // What did nothing or hurt, they never do twice. And in each garden they live on what's good there, be it a stone.
        foreach (var g in all) Require(g.Tastes.Where(t => t.Gives <= 0).GroupBy(t => t.Kind).All(k => k.Count() == 1), $"Garden {g.Seed}: {string.Join(" ", g.Tastes.Select(t => $"{t.Kind}:{t.Gives}"))}");
        foreach (string color in Colors) Require(there.Any(g => g.Good == color && g.Died == 0 && g.Tastes.TakeLast(5).All(t => t.Color == color)), $"Nobody lives on what's {color}.");
        Require(knowing.All(g => g.Tastes.All(t => t.Gives > 0)), "Whoever knows it all never tastes anything else.");
        Console.WriteLine($"PASS: #770 {lived} of {there.Length} butterflies find out what they live on, after {wrong[wrong.Length / 2]} wrong tries in the middle and {wrong[^1]} at most");
    }

    /// <summary>For pictures: GARDENS is how many, REFILL after how many ticks a flower has something again (0 for always), KEEPS for how long they remember what was where, KNOWS=1 for creatures that know everything, and OUT is the file.</summary>
    internal static void Show()
    {
        static int Number(string name, int other) => int.TryParse(Environment.GetEnvironmentVariable(name), out int n) ? n : other;
        var all = Fly(Number("KNOWS", 0) == 0, Number("GARDENS", 100), Number("REFILL", 0), Number("KEEPS", 5_000));
        foreach (var g in all) Console.WriteLine($"{g.Seed}: good is {g.Good}{(g.There ? "" : " (none here)")}, {(g.Died == 0 ? "lives" : "dies at " + g.Died)}: {string.Join(" ", g.Tastes.Take(24).Select(t => t.Color + (t.Gives > 0 ? "+" : t.Gives < 0 ? "-" : "")))}");
        Console.WriteLine($"{all.Count(g => g.Died == 0)} of {all.Length} live."); if (Environment.GetEnvironmentVariable("OUT") is { } file) File.WriteAllText(file, JsonSerializer.Serialize(all));
    }

    internal sealed record Taste(long Tick, string Spot, int Kind, string Color, int Gives);
    internal sealed record Spot(int X, int Y, int Kind, string Color, int Gives);
    internal sealed record Garden(int Seed, string Good, bool There, long Died, Spot[] Spots, Taste[] Tastes);

    private static Garden[] Fly(bool learns, int many, int refill, int keeps)
    {
        var all = new Garden[many]; Parallel.For(0, many, new ParallelOptions { MaxDegreeOfParallelism = 2 }, seed => all[seed] = One(seed, learns, refill, keeps)); return all;
    }

    private static Garden One(int seed, bool learns, int refill, int keeps)
    {
        const string Me = "wing"; var dice = new Random(seed); using var game = EngineSession.Connect(new(1, "garden" + seed, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.DefineNeed(new("food", 100, 1));
        // Twelve kinds of things, each with a color and a shape. In each garden everything of one color is good, and one of the kinds hurts.
        string good = Colors[dice.Next(6)]; int bad = dice.Next(12); var kinds = Enumerable.Range(0, 12).Select(i => (Id: "k" + i, Color: Colors[i % 6], Shape: Shapes[dice.Next(4)], Gives: i == bad ? -20 : Colors[i % 6] == good ? 45 : 0)).ToArray();
        foreach (var k in kinds) { game.DefineResource(new(k.Id, 1_000_000) { Looks = [k.Color, k.Shape] }); game.DefineAction(new("taste-" + k.Id, 1, k.Id, 1, 1, k.Gives == 0 ? [] : [new("food", k.Gives)])); }
        // Thirty spots, each with one thing. From each one flies to the five nearest.
        var at = Enumerable.Range(0, 30).Select(_ => (X: dice.Next(100), Y: dice.Next(100), Kind: dice.Next(12))).Select(s => new Spot(s.X, s.Y, s.Kind, kinds[s.Kind].Color, kinds[s.Kind].Gives)).ToArray();
        long Far(int a, int b) => (long)(at[a].X - at[b].X) * (at[a].X - at[b].X) + (long)(at[a].Y - at[b].Y) * (at[a].Y - at[b].Y);
        for (int i = 0; i < 30; i++) game.SupplyTarget(new("t" + i, kinds[at[i].Kind].Id, refill > 0 && at[i].Gives > 0 ? 1 : 900_000, 1));
        var near = Enumerable.Range(0, 30).Select(i => Enumerable.Range(0, 30).Where(o => o != i).OrderBy(o => Far(i, o)).Take(5).ToHashSet()).ToArray(); for (int i = 0; i < 30; i++) foreach (int o in near[i]) near[o].Add(i);
        game.SetupAutonomy(new([.. Enumerable.Range(0, 30).Select(i => new Site("s" + i, [.. near[i].Order().Select(o => "s" + o)], ["t" + i]))], Retention: keeps)); int map = 0;
        for (int i = 0; i < 30; i++) foreach (int o in near[i].Order()) game.ReviseHabitat(new(++map, "connect", "s" + i, "s" + o, 1 + (int)(Math.Sqrt(Far(i, o)) / 8)));
        game.BindActor(new(Me, Me, "creature")); game.AddNeed(new(Me, "food", 80)); game.EnrollActor(new(Me, "s0", 70) { Learns = learns });

        var again = new SortedDictionary<long, int>(); var revision = Enumerable.Repeat(1, 30).ToArray(); var tastes = new List<Taste>(); long batch = 0, died = 0; int empty = 0;
        for (long t = 1; t <= 600 && died == 0; t++)
        {
            for (bool caught = false; !caught;)
            {
                var r = game.AdvanceAutonomy(new(t, 256, ++batch)); caught = r.CaughtUp;
                foreach (var e in r.Events.Where(e => e.Kind == "completed")) { int spot = int.Parse(e.Step!.TargetId![1..]); tastes.Add(new(t, e.SiteId, at[spot].Kind, at[spot].Color, at[spot].Gives)); if (refill > 0 && at[spot].Gives > 0) again[t + refill] = spot; }
            }
            foreach (var (when, spot) in again.TakeWhile(x => x.Key <= t).ToArray()) { again.Remove(when); game.SupplyTarget(new("t" + spot, kinds[at[spot].Kind].Id, 1, ++revision[spot])); }
            empty = game.ReadBehavior(new(Me)).Levels!.Single().Level == 0 ? empty + 1 : 0; if (empty > 60) died = t;
        }
        return new(seed, good, at.Any(s => s.Gives > 0), died, at, [.. tastes]);
    }

    /// <summary>A crowd in one garden. Every flower has one sip and fills up after so many ticks, or after a random time around that, or never.</summary>
    internal static void Crowd()
    {
        foreach (int keeps in new[] { 100, 5_000 }) foreach (int people in new[] { 1, 3, 6 }) foreach (var (refill, spread, dead) in new[] { (40, 0, 0), (40, 30, 0), (120, 60, 0), (40, 10, 2), (100_000, 0, 0) })
        {
            int lived = 0, sips = 0, walks = 0, late = 0; long empty = 0; var waits = new List<long>(); object door = new();
            Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 3 }, seed =>
            {
                var dice = new Random(seed); using var game = EngineSession.Connect(new(1, "crowd" + seed, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("nectar", 1_000_000)); game.DefineAction(new("sip", 1, "nectar", 1, 1, [new("food", 45)]));
                int n = 4 + 2 * people + (dead == 0 ? 0 : 2 * people); var at = Enumerable.Range(0, n).Select(_ => (X: dice.Next(40), Y: dice.Next(40))).ToArray(); for (int i = 0; i < n; i++) game.SupplyTarget(new("t" + i, "nectar", 1, 1));
                game.SetupAutonomy(new([.. Enumerable.Range(0, n).Select(i => new Site("s" + i, [.. Enumerable.Range(0, n).Where(o => o != i).Select(o => "s" + o)], ["t" + i]))], Retention: keeps)); int map = 0;
                for (int i = 0; i < n; i++) for (int o = 0; o < n; o++) if (o != i) game.ReviseHabitat(new(++map, "connect", "s" + i, "s" + o, 1 + (int)(Math.Sqrt((at[i].X - at[o].X) * (at[i].X - at[o].X) + (at[i].Y - at[o].Y) * (at[i].Y - at[o].Y)) / 8)));
                for (int p = 0; p < people; p++) { game.BindActor(new("w" + p, "w" + p, "creature")); game.AddNeed(new("w" + p, "food", 80)); game.EnrollActor(new("w" + p, "s" + p, 70)); }
                var again = new List<(long When, int Spot)>(); var revision = Enumerable.Repeat(1, n).ToArray(); long batch = 0, zero = 0; int s = 0, w = 0; var zeros = new int[people]; var died = new bool[people];
                for (long t = 1; t <= 1_000; t++)
                {
                    for (bool caught = false; !caught;)
                    {
                        var r = game.AdvanceAutonomy(new(t, 256, ++batch)); caught = r.CaughtUp;
                        foreach (var e in r.Events) if (e.Kind == "completed") { s++; if (dead == 0 || int.Parse(e.Step!.TargetId![1..]) % (dead + 1) != 0) again.Add((t + refill + (spread == 0 ? 0 : dice.Next(-spread, spread + 1)), int.Parse(e.Step!.TargetId![1..]))); } else if (e.Kind == "arrived") w++; else if (e.Kind == "failed" || e.Kind == "blocked") late++;
                    }
                    foreach (var x in again.Where(x => x.When <= t).ToArray()) { again.Remove(x); game.SupplyTarget(new("t" + x.Spot, "nectar", 1, ++revision[x.Spot])); }
                    for (int p = 0; p < people; p++) { bool gone = game.ReadBehavior(new("w" + p)).Levels!.Single().Level == 0; zeros[p] = gone ? zeros[p] + 1 : 0; died[p] |= zeros[p] > 60; if (gone) zero++; }
                }
                var learned = Enumerable.Range(0, people).SelectMany(p => game.ReadAutonomy(new("w" + p)).Actor!.Comebacks ?? []).Select(c => c.Within).ToArray(); lock (door) { waits.AddRange(learned); lived += died.Count(d => !d); sips += s; walks += w; empty += zero; }
            });
            Console.WriteLine($"remember {keeps}, {people} of them, back after {refill}+-{spread}{(dead > 0 ? ", every third never" : "")}: {lived} of {40 * people} live, {sips} sips, {walks} steps, food at 0 for {empty}, they expect {(waits.Count == 0 ? "nothing" : string.Join("/", new[] { 0, 1, 2, 3, 4 }.Select(q => waits.Order().ElementAt(q * (waits.Count - 1) / 4))))}");
        }
    }
}
