#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>A butterfly that nobody has told what food is.</summary>
internal static class GardensContract
{
    internal static void Check(string directory) => Hundred();

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private static readonly int Refill = int.Parse(Environment.GetEnvironmentVariable("REFILL") ?? "60");
    private static readonly string[] Colours = ["red", "blue", "white", "yellow", "grey", "green"], Shapes = ["cup", "ball", "flat", "spike"];

    internal static void Hundred()
    {
        int lived = 0, tried = 0; var gardens = new List<object>(); int many = int.Parse(Environment.GetEnvironmentVariable("GARDENS") ?? "100");
        for (int seed = 0; seed < many; seed++)
        {
            var dice = new Random(seed); using var game = EngineSession.Connect(new(1, "garden" + seed, ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); string me = "wing"; game.DefineNeed(new("food", 100, 1));
            // Twelve kinds of things, each with a colour and a shape. In each garden something else is good: everything of one colour, and one of the kinds hurts.
            string good = Colours[dice.Next(6)]; int bad = dice.Next(12); var kinds = Enumerable.Range(0, 12).Select(i => (Id: "k" + i, Colour: Colours[i % 6], Shape: Shapes[dice.Next(4)], Gives: i == bad ? -20 : Colours[i % 6] == good ? 45 : 0)).ToArray();
            foreach (var k in kinds) { game.DefineResource(new(k.Id, 1_000_000) { Looks = [k.Colour, k.Shape] }); game.DefineAction(new("taste-" + k.Id, 1, k.Id, 1, 1, k.Gives == 0 ? [] : [new("food", k.Gives)])); }
            // Thirty spots. From each one flies to the five nearest.
            var at = Enumerable.Range(0, 30).Select(_ => (X: dice.Next(100), Y: dice.Next(100), Kind: dice.Next(12))).ToArray(); double Far(int a, int b) => Math.Sqrt(Math.Pow(at[a].X - at[b].X, 2) + Math.Pow(at[a].Y - at[b].Y, 2));
            for (int i = 0; i < 30; i++) game.SupplyTarget(new("t" + i, kinds[at[i].Kind].Id, kinds[at[i].Kind].Gives > 0 ? 1 : 900_000, 1)); var again = new SortedDictionary<long, int>(); var revision = new int[30];
            var near = Enumerable.Range(0, 30).Select(i => Enumerable.Range(0, 30).Where(o => o != i).OrderBy(o => Far(i, o)).Take(5).ToHashSet()).ToArray(); for (int i = 0; i < 30; i++) foreach (int o in near[i]) near[o].Add(i);
            game.SetupAutonomy(new([.. Enumerable.Range(0, 30).Select(i => new Site("s" + i, [.. near[i].Order().Select(o => "s" + o)], ["t" + i]))], Retention: 5_000)); int map = 0; for (int i = 0; i < 30; i++) foreach (int o in near[i]) game.ReviseHabitat(new(++map, "connect", "s" + i, "s" + o, Math.Max(1, (int)(Far(i, o) / 8))));
            game.BindActor(new(me, me, "creature")); game.AddNeed(new(me, "food", 80)); game.EnrollActor(new(me, "s0", 70) { Learns = Environment.GetEnvironmentVariable("KNOWS") == null ? true : null });
            long batch = 0; int empty = 0; var ate = new List<object>(); long died = 0;
            for (long t = 1; t <= 600 && died == 0; t++)
            {
                bool caught; do { var r = game.AdvanceAutonomy(new(t, 256, ++batch)); foreach (var e in r.Events) if (e.Kind == "completed") { int spot = int.Parse(e.Step!.TargetId![1..]), k = at[spot].Kind; if (kinds[k].Gives > 0) { revision[spot] = Math.Max(1, revision[spot]); again[t + Refill] = spot; } ate.Add(new { t, spot = e.SiteId, kind = k, colour = kinds[k].Colour, gives = kinds[k].Gives }); } caught = r.CaughtUp; } while (!caught);
                foreach (var (when, spot) in again.TakeWhile(x => x.Key <= t).ToArray()) { again.Remove(when); game.SupplyTarget(new("t" + spot, kinds[at[spot].Kind].Id, 1, revision[spot] += 1)); }
                empty = game.ReadBehavior(new(me)).Levels!.Single().Level == 0 ? empty + 1 : 0; if (empty > 60) died = t;
            }
            bool there = at.Any(a => kinds[a.Kind].Gives > 0); lived += died == 0 ? 1 : 0; tried += ate.Count;
            gardens.Add(new { seed, good, there, died, spots = at.Select(a => new { a.X, a.Y, kind = a.Kind, colour = kinds[a.Kind].Colour, gives = kinds[a.Kind].Gives }), ate });
            Console.WriteLine($"{seed}: good is {good}{(there ? "" : " (none here)")}, {(died == 0 ? "lives" : "dies at " + died)}: {string.Join(" ", ate.Take(24).Select(a => JsonSerializer.SerializeToElement(a)).Select(a => a.GetProperty("colour").GetString() + (a.GetProperty("gives").GetInt32() is > 0 ? "+" : a.GetProperty("gives").GetInt32() < 0 ? "-" : "")))}");
        }
        Console.WriteLine($"{lived} of {many} live."); if (Environment.GetEnvironmentVariable("OUT") is { } file) File.WriteAllText(file, JsonSerializer.Serialize(gardens));
    }
}
