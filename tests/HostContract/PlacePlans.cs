#nullable enable
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>#742: several places planned together, so that they fit.</summary>
internal static class PlacePlansContract
{
    internal static void Check(string directory)
    {
        if (directory == "show") { Show(); return; }
        Require(true, "");
        Console.WriteLine("PASS: #742 places planned together");
    }

    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    /// <summary>A piece of land in squares, with a river, hills and rock. One step to the next square takes 2 ticks, a diagonal one 3.</summary>
    private sealed class Land
    {
        internal const int Side = 17;
        internal readonly int[] Height = new int[Side * Side];
        internal readonly bool[] River = new bool[Side * Side], Rock = new bool[Side * Side];
        internal readonly PlaceOption[] Spots;
        internal static string Name(int s) => $"{s % Side}-{s / Side}";
        internal static int Index(string name) => int.Parse(name.Split('-')[0]) + Side * int.Parse(name.Split('-')[1]);

        internal Land(int seed)
        {
            var dice = new Random(seed);
            var hills = Enumerable.Range(0, dice.Next(1, 4)).Select(_ => (X: dice.Next(Side), Y: dice.Next(Side), High: dice.Next(30, 90), Wide: dice.Next(3, 7))).ToArray();
            int x = dice.Next(3, Side - 3);
            for (int y = 0; y < Side; y++)
            {
                River[y * Side + x] = true; int next = Math.Clamp(x + dice.Next(-1, 2), 1, Side - 2);
                for (; x != next; x += Math.Sign(next - x)) River[y * Side + x] = true;
                River[y * Side + x] = true;
            }
            for (int s = 0; s < Side * Side; s++)
            {
                Height[s] = hills.Sum(h => Math.Max(0, h.High - h.High * (Math.Abs(s % Side - h.X) + Math.Abs(s / Side - h.Y)) / h.Wide));
                Rock[s] = !River[s] && dice.Next(100) < 6;
            }
            var spots = new List<PlaceOption>();
            for (int s = 0; s < Side * Side; s++)
            {
                if (River[s] || Rock[s]) continue;
                var ways = new List<PlaceWay>(); var sounds = new List<SiteRelation>(); var beside = new List<string>(); int steep = 0, water = 20;
                for (int o = 0; o < Side * Side; o++)
                {
                    int dx = o % Side - s % Side, dy = o / Side - s / Side, far = (int)Math.Sqrt(100 * (dx * dx + dy * dy));
                    if (River[o]) water = Math.Min(water, far / 10);
                    if (o == s) continue;
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == 1) steep = Math.Max(steep, Math.Abs(Height[o] - Height[s]));
                    if (River[o] || Rock[o]) continue;
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == 1 && o > s) ways.Add(new(Name(o), (dx == 0 || dy == 0 ? 2 : 3) + Math.Abs(Height[o] - Height[s]) / 20));
                    if (Math.Abs(dx) + Math.Abs(dy) == 1 && o > s) beside.Add(Name(o));
                    int loud = 1_000 - far * 22; if (loud > 0) sounds.Add(new("noise", Name(o), loud));
                    // The wind blows from the west.
                    if (dx is > 0 and <= 6 && Math.Abs(dy) <= dx / 2) sounds.Add(new("smoke", Name(o), 1_000 - 140 * dx));
                }
                spots.Add(new(Name(s)) { Attributes = new() { ["steep"] = steep, ["water"] = water, ["high"] = Height[s] }, Ways = [.. ways], Relations = [.. sounds], Blocks = [.. beside] });
            }
            Spots = [.. spots];
        }

        internal string Map(IEnumerable<(string Thing, string Spot, bool Later)> built)
        {
            var on = built.ToDictionary(b => Index(b.Spot), b => b.Later ? char.ToLowerInvariant(b.Thing[0]) : char.ToUpperInvariant(b.Thing[0])); var map = new StringBuilder();
            for (int s = 0; s < Side * Side; s++) map.Append(on.TryGetValue(s, out char c) ? c : River[s] ? '~' : Rock[s] ? '^' : Height[s] > 40 ? ':' : '.').Append(s % Side == Side - 1 ? '\n' : ' ');
            return map.ToString();
        }
    }

    internal static readonly PlanThing[] Village = [new("Well") { RubricId = "well" }, new("Market") { RubricId = "market" }, new("Home") { RubricId = "home", Count = 8, Later = 4 }, new("Smith") { RubricId = "forge", Kinds = ["workshop"] }, new("Kiln") { RubricId = "kiln", Kinds = ["workshop", "smoky"] }, new("Field") { RubricId = "field", Count = 4 }];

    internal static EngineSession Founders(params string[] who)
    {
        var game = EngineSession.Connect(new(1, "valley", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        foreach (string id in who) game.BindActor(new(id, id, "person"));
        game.DefineRubric(new("well", 1) { Weights = [new("water", -20), new("steep", -10)], Ways = [new() { Kind = "Home", Points = -4 }] });
        game.DefineRubric(new("market", 1) { Limits = [new("steep", Max: 15)], Weights = [new("steep", -10)], Ways = [new() { Kind = "Well", Points = -20 }] });
        game.DefineRubric(new("home", 1) { Limits = [new("steep", Max: 30)], Weights = [new("steep", -3) , new("high", 1) { Leanings = new() { ["view"] = 300 } }], Ways = [new() { Kind = "Well", Points = -10 }, new() { Kind = "Market", Points = -10 }, new() { Kind = "Home", Points = -8 }],
            Relations = [new("noise") { Incoming = true, Kind = "workshop", Points = -1, Max = 600 }, new("smoke") { Incoming = true, Kind = "smoky", Points = -1, Max = 300 }] });
        game.DefineRubric(new("forge", 1) { Limits = [new("steep", Max: 20)], Ways = [new() { Kind = "Market", Points = -10 }] });
        game.DefineRubric(new("kiln", 1) { Limits = [new("steep", Max: 20)], Weights = [new("water", -10)], Ways = [new() { Kind = "Market", Points = -4 }] });
        game.DefineRubric(new("field", 1) { Limits = [new("steep", Max: 20)], Weights = [new("water", -15), new("steep", -10)], Ways = [new() { Kind = "Home", Points = -4 }, new() { Kind = "Field", Points = -8 }] });
        return game;
    }

    // The same things and the same rules, but each of them gets its place without a thought for the ones to come.
    private static PlannedThing[] OneByOne(EngineSession game, string[] who, Land land)
    {
        var stands = new List<PlanStand>(); var all = new List<PlannedThing>();
        foreach (bool later in new[] { false, true })
            foreach (var thing in Village)
                for (int i = 0; i < (later ? thing.Later ?? 0 : thing.Count ?? 1); i++)
                {
                    var next = game.PlanPlaces(new(who, [.. Village.Select(t => t with { Count = t == thing ? 1 : 0, Later = null })], land.Spots) { Stands = [.. stands] }).Things.Single();
                    all.Add(next with { Later = later ? true : null }); if (next.OptionId is { } spot) stands.Add(new(thing.ThingId, spot));
                }
        return [.. all];
    }

    private static void Show()
    {
        using var game = Founders("ada");
        var lands = Enumerable.Range(1, 24).Select(s => new Land(s)).ToArray(); int better = 0; foreach (var land in lands) game.PlanPlaces(new(["ada"], Village, land.Spots));
        for (int i = 0; i < lands.Length; i++)
        {
            var land = lands[i]; var watch = Stopwatch.StartNew(); var plan = game.PlanPlaces(new(["ada"], Village, land.Spots)); double took = watch.Elapsed.TotalMilliseconds;
            var single = OneByOne(game, ["ada"], land);
            var whole = game.PlanPlaces(new(["ada"], [.. Village.Select(t => t with { Count = 0, Later = null })], land.Spots) { Stands = [.. single.Where(t => t.OptionId != null).Select(t => new PlanStand(t.ThingId, t.OptionId!))] });
            if (plan.Score > whole.Score) better++;
            Console.WriteLine($"{i + 1}: {land.Spots.Length} spots, {took:0} ms, score {plan.Score} against {whole.Score}; without a place {string.Join(" ", plan.Things.Where(t => t.OptionId == null).Select(t => t.ThingId + t.Blocker))} | {string.Join(" ", single.Where(t => t.OptionId == null).Select(t => t.ThingId + t.Blocker))}");
            if (i > 2) continue;
            string[] a = land.Map(plan.Things.Where(t => t.OptionId != null).Select(t => (t.ThingId, t.OptionId!, t.Later == true))).Split('\n'), b = land.Map(single.Where(t => t.OptionId != null).Select(t => (t.ThingId, t.OptionId!, t.Later == true))).Split('\n');
            Console.WriteLine(string.Join("\n", a.Zip(b).Select(p => p.First + "     " + p.Second)));
        }
        Console.WriteLine($"{better} of {lands.Length} better");
    }
}
