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
        foreach (var scene in new Action[] { TheSameRules, AlmostTheBest, WhatTheyAreCalled }) scene();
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

    /// <summary>Small pieces of land and rules thrown together, with everything that a rubric can ask about other places.</summary>
    private sealed class Mixed
    {
        internal readonly string[] Who; internal readonly PlaceOption[] Spots; internal readonly PlanThing[] Things; internal readonly PlanStand[] Stands; internal readonly Rubric[] Rubrics;
        private readonly Random dice; private readonly bool limits; private readonly Func<string, string> called;
        private static readonly string[] Kinds = ["green", "loud", "old"], Relations = ["noise", "sees"], Leanings = ["calm", "proud"];

        internal Mixed(int seed, int spots, int things, bool limits, Func<string, string>? called = null)
        {
            (dice, this.limits, this.called) = (new(seed), limits, called ?? (x => x));
            Who = [.. Enumerable.Range(0, dice.Next(1, 4)).Select(i => C($"p{i}"))];
            Rubrics = [.. Enumerable.Range(0, 3).Select(i => Rule($"r{i}"))];
            Things = [.. Enumerable.Range(0, things).Select(i => new PlanThing(C($"t{i}")) { RubricId = dice.Next(8) == 0 ? null : $"r{dice.Next(3)}", Kinds = dice.Next(2) == 0 ? [Kinds[dice.Next(3)]] : null, Count = dice.Next(0, 3), Later = dice.Next(3) == 0 ? 1 : null })];
            Spots = [.. Enumerable.Range(0, spots).Select(i => new PlaceOption(C($"s{i:D2}"))
            {
                Attributes = new() { ["dry"] = dice.Next(0, 10) }, Kinds = dice.Next(5) == 0 ? [Kinds[dice.Next(3)]] : null, Ticks = dice.Next(0, 9), Peers = dice.Next(4) == 0 ? [Who[0]] : null,
                Ways = [.. Enumerable.Range(i + 1, Math.Min(3, spots - i - 1)).Where(_ => dice.Next(4) > 0).Select(o => new PlaceWay(C($"s{o:D2}"), dice.Next(1, 6))).Concat(dice.Next(3) == 0 ? [new("road", dice.Next(1, 9))] : [])],
                Relations = [.. Enumerable.Range(i + 1, spots - i - 1).Where(_ => dice.Next(3) == 0).Select(o => new SiteRelation(Relations[dice.Next(2)], C($"s{o:D2}"), dice.Next(1, 1_001)) { Incoming = dice.Next(2) == 0 ? true : null }).Concat(dice.Next(3) == 0 ? [new("sees", "road", dice.Next(1, 1_001))] : [])],
                Blocks = i + 1 < spots && dice.Next(4) == 0 ? [C($"s{i + 1:D2}")] : null
            })];
            Stands = [.. Enumerable.Range(0, spots).Where(_ => dice.Next(9) == 0).Select(i => new PlanStand(Things[dice.Next(things)].ThingId, C($"s{i:D2}")))];
        }

        private string C(string name) => called(name);
        private int? Maybe(int most, int chance) => limits && dice.Next(chance) == 0 ? dice.Next(most) : null;
        private int Points() => dice.Next(-9, 10);
        private Dictionary<string, int>? Leaning() => dice.Next(3) == 0 ? new() { [Leanings[dice.Next(2)]] = dice.Next(-300, 300) } : null;

        private Rubric Rule(string id) => new(id, 1)
        {
            Weights = [new("dry", Points() * 20) { Leanings = Leaning() }], Distance = dice.Next(3) == 0 ? Points() : null, Limits = limits && dice.Next(3) == 0 ? [new("dry", Max: dice.Next(4, 10))] : null,
            Relations = [.. Relations.Select(r => new RubricRelation(r) { Incoming = dice.Next(2) == 0 ? true : null, Kind = dice.Next(3) == 0 ? C("t0") : Kinds[dice.Next(3)], Points = Points(), Leanings = Leaning(), Max = Maybe(1_001, 3) }).Append(new("sees") { SiteId = "road", Points = Points() })],
            Ways = [.. Kinds.Take(2).Select(k => new RubricWay { Kind = k, Points = Points() * 40, Leanings = Leaning(), Max = 5 + Maybe(40, 4) }).Append(new() { SiteId = "road", Points = Points() }).Append(new() { Kind = C("t1"), Points = Points() * 40 })]
        };

        internal EngineSession Start()
        {
            var game = EngineSession.Connect(new(1, "mixed", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
            for (int i = 0; i < Who.Length; i++)
            {
                game.BindActor(new(Who[i], Who[i], "person")); game.SetCharacter(new(Who[i], 1) { Leanings = new() { ["calm"] = new Random(i).Next(-100, 101), ["proud"] = new Random(i + 9).Next(-100, 101) } });
            }
            foreach (var r in Rubrics) game.DefineRubric(r);
            return game;
        }

        internal PlacePlan Plan(EngineSession game, bool explain = false) => game.PlanPlaces(new(Who, Things, Spots) { Stands = Stands, Explain = explain ? true : null });

        // The same land, with everything where the plan puts it, as options for one person who chooses a single place.
        internal PlaceOption[] Built(IEnumerable<(string Thing, string Spot)> all)
        {
            var on = all.ToDictionary(x => x.Spot, x => Things.Single(t => t.ThingId == x.Thing)); var both = Spots.ToDictionary(s => s.OptionId, s => (s.Relations ?? []).ToList());
            foreach (var s in Spots) foreach (var r in s.Relations ?? []) if (both.TryGetValue(r.Other, out var there)) there.Add(new(r.Relation, s.OptionId, r.Value) { Incoming = r.Incoming == true ? null : true });
            return [.. Spots.Select(s => s with { Relations = [.. both[s.OptionId]], Kinds = on.TryGetValue(s.OptionId, out var thing) ? [.. (s.Kinds ?? []).Concat(thing.Kinds ?? []).Append(thing.ThingId).Distinct()] : s.Kinds })];
        }
    }

    // Whatever a plan says about a thing, choosePlace says as well about its spot, with everything else where the plan puts it. No spot is used twice, or next to one that it blocks, and every limit holds.
    private static void TheSameRules()
    {
        int placed = 0, without = 0, limited = 0;
        for (int seed = 0; seed < 300; seed++)
        {
            var land = new Mixed(seed, 14, 4, limits: seed % 3 > 0); using var game = land.Start(); var plan = land.Plan(game, explain: true);
            var all = plan.Things.Where(t => t.OptionId != null).Select(t => (Thing: t.ThingId, Spot: t.OptionId!)).Concat(land.Stands.Select(s => (Thing: s.ThingId, Spot: s.OptionId))).ToArray();
            Require(all.Select(x => x.Spot).Distinct().Count() == all.Length, $"{seed}: a spot is used twice.");
            foreach (var s in land.Spots.Where(s => s.Blocks != null)) foreach (string o in s.Blocks!) Require(land.Stands.Any(x => x.OptionId == s.OptionId) && land.Stands.Any(x => x.OptionId == o) || !(all.Any(x => x.Spot == s.OptionId) && all.Any(x => x.Spot == o)), $"{seed}: {s.OptionId} and {o} can't both be used.");
            foreach (var kind in land.Things) Require(plan.Things.Count(t => t.ThingId == kind.ThingId && t.Later == null) == (kind.Count ?? 1) && plan.Things.Count(t => t.ThingId == kind.ThingId && t.Later == true) == (kind.Later ?? 0), $"{seed}: not as many as asked for.");
            var built = land.Built(all); long whole = 0;
            foreach (var (thing, spot) in all)
            {
                string? rubric = land.Things.Single(t => t.ThingId == thing).RubricId; var told = plan.Things.FirstOrDefault(t => t.OptionId == spot); long sum = 0;
                foreach (string who in land.Who)
                {
                    if (rubric == null) continue;
                    var choice = game.ChoosePlace(new(who, rubric) { Options = built, Explain = true }); var here = choice.Places!.SingleOrDefault(p => p.Id == spot);
                    Require(here != null || told == null, $"{seed}: {thing} at {spot} is outside its limits for {who}.");
                    // What stands there already may be outside its limits. Without them it counts the same.
                    if (here == null)
                    {
                        string free = rubric + "-free"; game.DefineRubric(land.Rubrics.Single(r => r.RubricId == rubric) is var r ? r with { RubricId = free, Limits = null, Relations = [.. r.Relations!.Select(x => x with { Max = null })], Ways = [.. r.Ways!.Select(x => x with { Max = null })] } : null!);
                        here = game.ChoosePlace(new(who, free) { Options = built, Explain = true }).Places!.Single(p => p.Id == spot); limited++;
                    }
                    sum += here.Score;
                }
                whole += sum; if (told == null) continue;
                placed++; Require(told.Score == sum / land.Who.Length, $"{seed}: {thing} at {spot} has {told.Score} points in the plan, and {sum} by itself for {land.Who.Length}.");
                if (land.Who.Length == 1 && rubric != null)
                    Require(JsonSerializer.Serialize(told.Parts!.OrderBy(p => p.Kind + p.Id)) == JsonSerializer.Serialize(game.ChoosePlace(new(land.Who[0], rubric) { Options = built, Explain = true }).Places!.Single(p => p.Id == spot).Parts.OrderBy(p => p.Kind + p.Id)), $"{seed}: other reasons at {spot}: {string.Join(" ", told.Parts!.OrderBy(p => p.Kind + p.Id).Select(p => $"{p.Kind}:{p.Id}:{p.Points}:{p.Other}"))} against {string.Join(" ", game.ChoosePlace(new(land.Who[0], rubric) { Options = built, Explain = true }).Places!.Single(p => p.Id == spot).Parts.OrderBy(p => p.Kind + p.Id).Select(p => $"{p.Kind}:{p.Id}:{p.Points}:{p.Other}"))}; {string.Join(" ", built.Single(b => b.OptionId == spot).Relations!)}");
            }
            Require(plan.Score == whole / land.Who.Length, $"{seed}: {plan.Score} together, and {whole} for {land.Who.Length}."); without += plan.Things.Count(t => t.OptionId == null);
            Require(plan.Things.All(t => (t.OptionId == null) == (t.Blocker != null)), $"{seed}: a place and a reason for none.");
        }
        Require(placed > 700 && without > 100 && limited > 20, $"Setup: {placed} placed, {without} without a place, {limited} outside their limits.");
    }

    // On small pieces of land every plan can be tried.
    private static void AlmostTheBest()
    {
        int best = 0, all = 0; long lost = 0, range = 0;
        for (int seed = 0; seed < 120; seed++)
        {
            var land = new Mixed(1_000 + seed, 7, 2, limits: false); using var game = land.Start(); var plan = land.Plan(game);
            string[] things = [.. plan.Things.Where(t => t.OptionId != null).Select(t => t.ThingId)]; if (things.Length < 2) continue;
            var taken = land.Stands.Select(s => s.OptionId).ToHashSet(); long most = long.MinValue, least = long.MaxValue; var none = land.Things.Select(t => t with { Count = 0, Later = null }).ToArray();
            void Try(int i, List<PlanStand> stands)
            {
                if (i == things.Length) { long score = game.PlanPlaces(new(land.Who, none, land.Spots) { Stands = [.. stands] }).Score; most = Math.Max(most, score); least = Math.Min(least, score); return; }
                foreach (var s in land.Spots)
                    if (!taken.Contains(s.OptionId) && !land.Spots.Any(o => taken.Contains(o.OptionId) && (o.Blocks?.Contains(s.OptionId) == true || s.Blocks?.Contains(o.OptionId) == true)))
                    {
                        taken.Add(s.OptionId); stands.Add(new(things[i], s.OptionId)); Try(i + 1, stands); stands.RemoveAt(stands.Count - 1); taken.Remove(s.OptionId);
                    }
            }
            Try(0, [.. land.Stands]);
            Require(plan.Score <= most, $"{seed}: better than the best."); all++; if (plan.Score == most) best++; lost += most - plan.Score; range += most - least;
        }
        Console.WriteLine($"  {best} of {all} the best there is; {100.0 * lost / range:0.00} % of the range lost");
        Require(all > 60 && best * 10 > all * 8 && lost * 50 < range, $"{best} of {all} are the best there is, and {lost} of {range} points are lost.");
    }

    // The same land with other names for everything gets the same plan.
    private static void WhatTheyAreCalled()
    {
        for (int seed = 0; seed < 150; seed++)
        {
            string? first = null;
            foreach (int naming in new[] { 0, 1, 2 })
            {
                var names = new Dictionary<string, string>(); var dice = new Random(seed * 10 + naming);
                string Called(string x) { if (naming == 0) return x; if (!names.TryGetValue(x, out string? y)) names.Add(x, y = $"{(char)('a' + dice.Next(26))}{(char)('a' + dice.Next(26))}-{names.Count}"); return y; }
                var land = new Mixed(seed, 14, 4, limits: seed % 2 == 0, Called); using var game = land.Start();
                string plan = string.Join(" ", land.Plan(game).Things.Select(t => $"{Array.FindIndex(land.Things, x => x.ThingId == t.ThingId)}@{Array.FindIndex(land.Spots, s => s.OptionId == t.OptionId)}:{t.Score}{t.Blocker}")); first ??= plan;
                Require(plan == first, $"{seed}, names {naming}: {plan} instead of {first}.");
            }
        }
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
            if (i > 5) continue;
            string[] a = land.Map(plan.Things.Where(t => t.OptionId != null).Select(t => (t.ThingId, t.OptionId!, t.Later == true))).Split('\n'), b = land.Map(single.Where(t => t.OptionId != null).Select(t => (t.ThingId, t.OptionId!, t.Later == true))).Split('\n');
            Console.WriteLine(string.Join("\n", a.Zip(b).Select(p => p.First + "     " + p.Second)));
        }
        Console.WriteLine($"{better} of {lands.Length} better");
    }
}
