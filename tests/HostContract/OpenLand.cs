#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>Villages on open land, where a building can stand anywhere and not only on a grid (docs/place-plans.md). With OUT, it writes them down for a picture.</summary>
internal static class OpenLandContract
{
    private const double Wide = 90, House = 6.5;
    private sealed record Spot(double X, double Y);

    internal static void Check(string directory)
    {
        int[] lands = [.. (Environment.GetEnvironmentVariable("LANDS") ?? "1,2,3,4,19").Split(',').Select(int.Parse)];
        var all = new List<object>(); int things = 0, moved = 0, far = 0; long planned = 0, single = 0;
        foreach (int seed in lands)
        {
            var dice = new Random(seed); double start = 20 + dice.NextDouble() * 50, bend = dice.NextDouble() * 6, turn = 8 + dice.NextDouble() * 14; double River(double y) => start + turn * Math.Sin(bend + y / 17) + y * (dice.Next(1) + 0.1);
            var hills = Enumerable.Range(0, dice.Next(1, 4)).Select(_ => (X: dice.NextDouble() * Wide, Y: dice.NextDouble() * Wide, High: dice.Next(3, 9), Wide: 12 + dice.NextDouble() * 18)).ToArray();
            var rocks = Enumerable.Range(0, 16).Select(_ => (X: dice.NextDouble() * Wide, Y: dice.NextDouble() * Wide, R: 1.5 + dice.NextDouble() * 2.5)).ToArray();
            double High(double x, double y) => hills.Sum(h => h.High * Math.Exp(-((x - h.X) * (x - h.X) + (y - h.Y) * (y - h.Y)) / (2 * h.Wide * h.Wide / 4)));
            var at = new List<Spot>();
            for (int tries = 0; tries < 12_000; tries++)
            {
                double x = 4 + dice.NextDouble() * (Wide - 8), y = 4 + dice.NextDouble() * (Wide - 8);
                if (Math.Abs(x - River(y)) < 7 || rocks.Any(r => Far(r.X, r.Y, x, y) < r.R + 4) || at.Any(s => Far(s.X, s.Y, x, y) < 3.4)) continue;
                at.Add(new(x, y));
            }
            var spots = at.Select((s, i) =>
            {
                var ways = new List<PlaceWay>(); var sounds = new List<SiteRelation>(); var blocks = new List<string>(); double steep = 0;
                for (int o = 0; o < at.Count; o++)
                {
                    if (o == i) continue;
                    var t = at[o]; double far = Far(s.X, s.Y, t.X, t.Y), rise = Math.Abs(High(s.X, s.Y) - High(t.X, t.Y)); if (far < 8) steep = Math.Max(steep, 100 * rise / far);
                    if (o > i && far < 9 && Math.Sign(s.X - River(s.Y)) == Math.Sign(t.X - River(t.Y))) ways.Add(new($"s{o}", (int)Math.Round(far + 3 * rise)));
                    if (o > i && far < House + 1) blocks.Add($"s{o}");
                    int loud = 1_000 - (int)(far * 40); if (far < 17) sounds.Add(new("noise", $"s{o}", loud));
                    if (t.X - s.X is > 0 and < 24 && Math.Abs(t.Y - s.Y) < (t.X - s.X) / 2) sounds.Add(new("smoke", $"s{o}", 1_000 - (int)(28 * far) is > 0 and var thick ? thick : 1));
                }
                return new PlaceOption($"s{i}") { Attributes = new() { ["steep"] = (int)steep, ["water"] = (int)Math.Abs(s.X - River(s.Y)) - 4, ["high"] = (int)(10 * High(s.X, s.Y)) }, Ways = [.. ways], Relations = [.. sounds], Blocks = [.. blocks] };
            }).ToArray();
            var pictures = new Dictionary<string, PlannedThing[]>(); var worth = new Dictionary<string, long>();
            foreach (var (name, how, alone, who) in new[] { ("exact", "exact", false, "ada"), ("own", "own", false, "ada"), ("ben", "own", false, "ben"), ("one", "own", true, "ada") })
            {
                using var game = EngineSession.Connect(new(1, "valley", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = how }); game.BindActor(new(who, who, "person"));
                game.DefineRubric(new("well", 1) { Weights = [new("water", -4), new("steep", -1)], Ways = [new() { Kind = "Home", Points = -2 }] });
                game.DefineRubric(new("market", 1) { Limits = [new("steep", Max: 15)], Weights = [new("steep", -1)], Ways = [new() { Kind = "Well", Points = -8 }] });
                game.DefineRubric(new("home", 1) { Limits = [new("steep", Max: 30)], Weights = [new("steep", -1)], Ways = [new() { Kind = "Well", Points = -4 }, new() { Kind = "Market", Points = -4 }, new() { Kind = "Home", Points = -3 }],
                    Relations = [new("noise") { Incoming = true, Kind = "workshop", Points = -1, Max = 400 }, new("smoke") { Incoming = true, Kind = "smoky", Points = -1, Max = 300 }] });
                game.DefineRubric(new("forge", 1) { Limits = [new("steep", Max: 20)], Ways = [new() { Kind = "Market", Points = -4 }] });
                game.DefineRubric(new("kiln", 1) { Limits = [new("steep", Max: 20)], Weights = [new("water", -2)], Ways = [new() { Kind = "Market", Points = -2 }] });
                game.DefineRubric(new("field", 1) { Limits = [new("steep", Max: 20)], Weights = [new("water", -3), new("steep", -1)], Ways = [new() { Kind = "Home", Points = -2 }, new() { Kind = "Field", Points = -3 }] });
                var village = PlacePlansContract.Village; var built = new List<PlannedThing>();
                if (!alone) built.AddRange(game.PlanPlaces(new([who], village, spots)).Things);
                else
                {
                    var stands = new List<PlanStand>();
                    foreach (bool later in new[] { false, true }) foreach (var thing in village) for (int i = 0; i < (later ? thing.Later ?? 0 : thing.Count ?? 1); i++)
                    {
                        var next = game.PlanPlaces(new([who], [.. village.Select(t => t with { Count = t == thing ? 1 : 0, Later = null })], spots) { Stands = [.. stands] }).Things.Single();
                        built.Add(next with { Later = later ? true : null }); if (next.OptionId is { } spot) stands.Add(new(thing.ThingId, spot));
                    }
                }
                pictures[name] = [.. built.Where(b => b.OptionId != null)];
                worth[name] = game.PlanPlaces(new([who], [.. village.Select(t => t with { Count = 0, Later = null })], spots) { Stands = [.. pictures[name].Select(b => new PlanStand(b.ThingId, b.OptionId!))] }).Score;
            }
            var best = pictures["exact"].Select(b => (b.ThingId, b.OptionId)).ToHashSet(); (planned, single) = (planned + worth["own"], single + worth["one"]);
            if (pictures["own"].Select(b => b.OptionId).SequenceEqual(pictures["ben"].Select(b => b.OptionId))) throw new Exception($"Ada and Ben build the same village on land {seed}.");
            foreach (var b in pictures["own"])
            {
                things++; if (best.Contains((b.ThingId, b.OptionId))) continue;
                moved++; var here = Where(b); if (!pictures["exact"].Any(o => o.ThingId == b.ThingId && Far(Where(o).X, Where(o).Y, here.X, here.Y) < 9)) far++;
            }
            Spot Where(PlannedThing b) => at[int.Parse(b.OptionId![1..])];
            all.Add(new { seed, river = Enumerable.Range(0, 91).Select(y => River(y)).ToArray(), rocks = rocks.Select(r => new[] { r.X, r.Y, r.R }).ToArray(), hills = hills.Select(h => new[] { h.X, h.Y, h.High, h.Wide }).ToArray(), spots = at.Count, pictures = pictures.ToDictionary(p => p.Key, p => p.Value.Select(b => new { thing = b.ThingId, x = Where(b).X, y = Where(b).Y, later = b.Later == true })) });
        }
        if (Environment.GetEnvironmentVariable("OUT") is { } file) File.WriteAllText(file, JsonSerializer.Serialize(all));
        string told = $"{moved} of {things} things aren't where the best plan has them, {far} of those are farther than a few steps. The villages are worth {planned}, and {single} without a plan.";
        if (things != 20 * lands.Length || moved * 4 < things || moved * 5 > things * 4 || far > 0 || planned <= single) throw new Exception(told);
        Console.WriteLine($"PASS: #742 villages on open land. {told}");
    }

    private static double Far(double x, double y, double a, double b) => Math.Sqrt((x - a) * (x - a) + (y - b) * (y - b));
}
