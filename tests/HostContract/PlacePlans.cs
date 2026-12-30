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
        foreach (var scene in new Action[] { TheSameRules, AlmostTheBest, NothingBetterNearby, WorthAnotherLook, WhatTheyAreCalled, BetterTogether, TheHarbor, WhoFoundsIt, EverybodyHasASay, WhatStandsStays, RoomForLater, NowBeforeLater, HelpIsNoExcuse, RoomForBoth, HousesInAField, WhyThere, WhoseItIs, WhatTheyLike, WhoIsGone, ThereIsAnEnd, WhatBlocksWhat, NoPlaceForIt, ToTaste, Refused, NothingChanges }) scene();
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

        /// <param name="room">How wide the square in the middle is that they may build on.</param>
        internal Land(int seed, int room = Side)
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
                if (!Free(s)) continue;
                var ways = new List<PlaceWay>(); var sounds = new List<SiteRelation>(); var beside = new List<string>(); int steep = 0, water = 20;
                for (int o = 0; o < Side * Side; o++)
                {
                    int dx = o % Side - s % Side, dy = o / Side - s / Side, far = (int)Math.Sqrt(100 * (dx * dx + dy * dy));
                    if (River[o]) water = Math.Min(water, far / 10);
                    if (o == s) continue;
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == 1) steep = Math.Max(steep, Math.Abs(Height[o] - Height[s]));
                    if (!Free(o)) continue;
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == 1 && o > s) ways.Add(new(Name(o), (dx == 0 || dy == 0 ? 2 : 3) + Math.Abs(Height[o] - Height[s]) / 20));
                    if (Math.Abs(dx) + Math.Abs(dy) == 1 && o > s) beside.Add(Name(o));
                    int loud = 1_000 - far * 22; if (loud > 0) sounds.Add(new("noise", Name(o), loud));
                    // The wind blows from the west.
                    if (dx is > 0 and <= 6 && Math.Abs(dy) <= dx / 2) sounds.Add(new("smoke", Name(o), 1_000 - 140 * dx));
                }
                spots.Add(new(Name(s)) { Attributes = new() { ["steep"] = steep, ["water"] = water, ["high"] = Height[s] }, Ways = [.. ways], Relations = [.. sounds], Blocks = [.. beside] });
            }
            Spots = [.. spots];
            bool Free(int s) => !River[s] && !Rock[s] && Math.Max(Math.Abs(s % Side - Side / 2), Math.Abs(s / Side - Side / 2)) * 2 <= room;
        }

        internal string Map(IEnumerable<(string Thing, string Spot, bool Later)> built)
        {
            var on = built.ToDictionary(b => Index(b.Spot), b => b.Later ? char.ToLowerInvariant(b.Thing[0]) : char.ToUpperInvariant(b.Thing[0])); var map = new StringBuilder();
            for (int s = 0; s < Side * Side; s++) map.Append(on.TryGetValue(s, out char c) ? c : River[s] ? '~' : Rock[s] ? '^' : Height[s] > 40 ? ':' : '.').Append(s % Side == Side - 1 ? '\n' : ' ');
            return map.ToString();
        }
    }

    internal static readonly PlanThing[] Village = [new("Well") { RubricId = "well" }, new("Market") { RubricId = "market" }, new("Home") { RubricId = "home", Count = 8, Later = 4 }, new("Smith") { RubricId = "forge", Kinds = ["workshop"] }, new("Kiln") { RubricId = "kiln", Kinds = ["workshop", "smoky"] }, new("Field") { RubricId = "field", Count = 4 }];

    internal static EngineSession Founders(params string[] who) => Founders(null, who);
    private static EngineSession Founders(string? how, string[] who)
    {
        var game = EngineSession.Connect(new(1, "valley", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = how });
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

        internal EngineSession Start(string? how = null)
        {
            var game = EngineSession.Connect(new(1, "mixed", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = how });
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
    // Which of them are at a place that keeps to their limits.
    private static bool[] Keeps(EngineSession game, Mixed land, (string Thing, string Spot)[] all)
    {
        var built = land.Built(all); var fine = new Dictionary<string, HashSet<string>>();
        foreach (string rubric in all.Select(x => land.Things.Single(t => t.ThingId == x.Thing).RubricId).OfType<string>().Distinct())
            fine[rubric] = [.. land.Who.Select(who => (game.ChoosePlace(new(who, rubric) { Options = built, Explain = true }).Places ?? []).Select(p => p.Id)).Aggregate((a, b) => a.Intersect(b))];
        return [.. all.Select(x => land.Things.Single(t => t.ThingId == x.Thing).RubricId is not { } r || fine[r].Contains(x.Spot))];
    }

    private static Mixed Odd(int seed) => new(20_000 + seed, 8 + seed % 13, 2 + seed % 5, limits: seed % 5 > 0);

    private static void TheSameRules()
    {
        int placed = 0, without = 0, limited = 0;
        // On the last few lands something only finds a place at the second or third look.
        foreach (int seed in Enumerable.Range(0, 300).Concat([1_559, 1_758, 1_833, 2_466, 2_923]))
        {
            var land = seed < 300 ? new Mixed(seed, 14, 4, limits: seed % 3 > 0) : Odd(seed - 1_000); using var game = land.Start(); var plan = land.Plan(game, explain: true);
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
            // Who stands there within the limits stays within them. And nothing goes without a place if there's still one where nobody minds it.
            (string Thing, string Spot)[] stood = [.. land.Stands.Select(s => (s.ThingId, s.OptionId))]; bool[] before = Keeps(game, land, stood), kept = Keeps(game, land, all);
            Require(before.Zip(kept.TakeLast(stood.Length)).All(p => !p.First || p.Second), $"{seed}: the plan harms what stands there: {Where(plan)}.");
            var open = land.Spots.Where(s => !all.Any(x => x.Spot == s.OptionId || s.Blocks?.Contains(x.Spot) == true || land.Spots.Single(o => o.OptionId == x.Spot).Blocks?.Contains(s.OptionId) == true)).ToArray();
            // Somebody who stands there can have one limit broken and another one kept. That case has a scene of its own.
            foreach (string thing in plan.Things.Where(t => t.OptionId == null && kept.All(k => k)).Select(t => t.ThingId).Distinct())
                foreach (var s in open)
                {
                    bool[] more = Keeps(game, land, [.. all, (thing, s.OptionId)]); Require(!more[^1] || kept.Zip(more).Any(p => p.First && !p.Second), $"{seed}: {thing} could still be at {s.OptionId}: {Where(plan)}.");
                }
        }
        Require(placed > 700 && without > 100 && limited > 20, $"Setup: {placed} placed, {without} without a place, {limited} outside their limits.");
    }

    // On small pieces of land every plan can be tried.
    private static void AlmostTheBest()
    {
        int best = 0, all = 0; long lost = 0, range = 0;
        for (int seed = 0; seed < 120; seed++)
        {
            var land = new Mixed(1_000 + seed, 7, 2, limits: false); using var game = land.Start("exact"); var plan = land.Plan(game);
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
        Require(all > 60 && best * 100 >= all * 94 && lost * 1_000 < range, $"{best} of {all} are the best there is, and {lost} of {range} points are lost.");
    }

    // The same land with other names for everything gets the same plan.
    // Moving one thing or letting two of them trade places never makes it better.
    private static void NothingBetterNearby()
    {
        int tried = 0;
        // The last ones are larger, and some things have no place there.
        foreach (int seed in Enumerable.Range(0, 190))
        {
            var land = seed < 150 ? new Mixed(2_000 + seed, 12, 4, limits: false) : new Mixed(2_000 + seed, 16, 7, limits: false); using var game = land.Start("exact"); var plan = land.Plan(game); int first = land.Stands.Length;
            var none = land.Things.Select(t => t with { Count = 0, Later = null }).ToArray(); var all = land.Stands.Concat(plan.Things.Where(t => t.OptionId != null).Select(t => new PlanStand(t.ThingId, t.OptionId!))).ToArray();
            long Score(PlanStand[] those) => game.PlanPlaces(new(land.Who, none, land.Spots) { Stands = those }).Score; bool Blocks(string a, string b) => a == b || land.Spots.Any(s => s.OptionId == a && s.Blocks?.Contains(b) == true || s.OptionId == b && s.Blocks?.Contains(a) == true);
            Require(Score(all) == plan.Score, $"{seed}: {plan.Score}, and {Score(all)} once it stands.");
            for (int i = first; i < all.Length; i++)
            {
                foreach (var s in land.Spots) if (!all.Where((_, o) => o != i).Any(o => Blocks(o.OptionId, s.OptionId))) { tried++; Require(Score([.. all.Select((x, o) => o == i ? x with { OptionId = s.OptionId } : x)]) <= plan.Score, $"{seed}: {all[i]} is better at {s.OptionId}."); }
                for (int j = i + 1; j < all.Length; j++) { tried++; Require(Score([.. all.Select((x, o) => o == i ? x with { OptionId = all[j].OptionId } : o == j ? x with { OptionId = all[i].OptionId } : x)]) <= plan.Score, $"{seed}: {all[i]} and {all[j]} should trade places."); }
            }
        }
        Require(tried > 3_000, $"Setup: {tried} tried.");
    }

    // On these lands the good plan is only found if they know who'd be the nearest once somebody has left, and if they look again for a place after others have found one.
    private static void WorthAnotherLook()
    {
        foreach (var (seed, least) in new[] { (9, 34_088), (434, 347_111) })
        {
            var land = Odd(seed); using var game = land.Start(); var plan = land.Plan(game); Require(plan.Score >= least, $"Land {seed}: {plan.Score} points, and there's a plan with {least}. {Where(plan)}");
        }
    }

    private static void WhatTheyAreCalled()
    {
        for (int seed = 0; seed < 150; seed++)
        {
            string? first = null;
            foreach (int naming in new[] { 0, 1, 2 })
            {
                var names = new Dictionary<string, string>(); var dice = new Random(seed * 10 + naming);
                string Called(string x) { if (naming == 0) return x; if (!names.TryGetValue(x, out string? y)) names.Add(x, y = $"{(char)('a' + dice.Next(26))}{(char)('a' + dice.Next(26))}-{names.Count}"); return y; }
                var land = new Mixed(seed, 14, 4, limits: seed % 2 == 0, Called); using var game = land.Start("exact");
                string plan = string.Join(" ", land.Plan(game).Things.Select(t => $"{Array.FindIndex(land.Things, x => x.ThingId == t.ThingId)}@{Array.FindIndex(land.Spots, s => s.OptionId == t.OptionId)}:{t.Score}{t.Blocker}")); first ??= plan;
                Require(plan == first, $"{seed}, names {naming}: {plan} instead of {first}.");
            }
        }
    }

    private static string Where(PlacePlan plan) => string.Join(" ", plan.Things.Select(t => $"{t.ThingId}@{t.OptionId ?? t.Blocker}"));
    private static void Refuse(string expected, Action act)
    {
        string? answer = null;
        try { act(); } catch (ArgumentException ex) { answer = ex.Message; }
        Require(answer?.Contains(expected, StringComparison.Ordinal) == true, $"Expected '{expected}', got '{answer ?? "accepted"}'.");
    }

    // They know roughly where everything goes, and then they put it a few steps from there, where they like it. So two founders never build the same village on the same land, and it's still about as good to live in as the best plan.
    private static void ToTaste()
    {
        using var game = Founders("ada", "ben"); using var exact = Founders("exact", ["ada", "ben"]); int things = 0, moved = 0, far = 0, apart = 0; long daily = 0, best = 0; int disturbed = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            var land = new Land(seed); PlacePlan Ask(EngineSession by, string who, PlaceOption[] spots) => by.PlanPlaces(new([who], Village, spots)); var (whole, ada, ben) = (Ask(exact, "ada", land.Spots), Ask(game, "ada", land.Spots), Ask(game, "ben", land.Spots));
            string[] there = [.. whole.Things.Select(t => $"{t.ThingId}@{t.OptionId}")]; var near = land.Spots.SelectMany(s => (s.Ways ?? []).SelectMany(w => new[] { (s.OptionId, w.Other), (w.Other, s.OptionId) })).ToLookup(w => w.Item1, w => w.Item2);
            foreach (var t in ada.Things) { things++; if (there.Contains($"{t.ThingId}@{t.OptionId}")) continue; moved++; if (!near[t.OptionId!].Any(o => there.Contains($"{t.ThingId}@{o}"))) far++; }
            Require(ada.Things.All(t => t.OptionId != null) && Where(ada) == Where(Ask(game, "ada", land.Spots)), $"{seed}: everything has its place, each time the same."); if (Where(ada) != Where(ben)) apart++;
            var (life, then) = (LifeIn(land, ada.Things), LifeIn(land, whole.Things)); daily += life.Daily; best += then.Daily; disturbed += life.Disturbed;
            // Without ways nothing is near anything, so it stays where the plan puts it.
            if (seed < 4) { PlaceOption[] islands = [.. land.Spots.Select(s => s with { Ways = null })]; Require(Where(Ask(game, "ada", islands)) == Where(Ask(exact, "ada", islands)), $"{seed}: no ways, but something moved."); }
        }
        Require(moved * 8 > things && moved * 2 < things && far == 0 && apart == 12, $"{moved} of {things} things aren't where the best plan has them, {far} of those are farther than a few steps, and on {apart} of 12 lands two founders build another village.");
        Require(daily * 100 < best * 112 && disturbed <= 2, $"Ways every day: {daily} ticks, and {best} with the best plan. {disturbed} homes are disturbed.");
    }

    /// <summary>What a village is like to live in, counted from the map alone and not from what the rubrics say.</summary>
    /// <param name="Daily">Ticks from each home to the well, the market and the nearest field.</param>
    /// <param name="Disturbed">Homes with loud work closer than ten squares or so, and homes with smoke of a kiln.</param>
    internal readonly record struct Life(long Daily, int Disturbed, int Later, int Placed);
    private static Life LifeIn(Land land, IEnumerable<PlannedThing> all)
    {
        var at = all.Where(t => t.OptionId != null).Select(t => (t.ThingId, Spot: Land.Index(t.OptionId!), Later: t.Later == true)).ToArray(); var homes = at.Where(t => t.ThingId == "Home").ToArray();
        var roads = new Dictionary<int, List<(int, int)>>(); foreach (var s in land.Spots) foreach (var w in s.Ways ?? []) foreach (var (a, b) in new[] { (Land.Index(s.OptionId), Land.Index(w.Other)), (Land.Index(w.Other), Land.Index(s.OptionId)) }) { if (!roads.TryGetValue(a, out var some)) roads.Add(a, some = []); some.Add((b, w.Ticks)); }
        long Far(string thing) { var far = new Dictionary<int, int>(); var next = new PriorityQueue<int, int>(); foreach (var t in at.Where(t => t.ThingId == thing)) next.Enqueue(t.Spot, 0); while (next.TryDequeue(out int here, out int ticks)) if (far.TryAdd(here, ticks)) foreach (var (o, more) in roads.GetValueOrDefault(here) ?? []) next.Enqueue(o, ticks + more); return homes.Where(h => !h.Later).Sum(h => (long)Math.Min(100, far.GetValueOrDefault(h.Spot, 100))); }
        bool Relates(int from, int to, string relation, int most) => land.Spots.Single(s => s.OptionId == Land.Name(from)).Relations!.Any(x => x.Relation == relation && x.Other == Land.Name(to) && x.Value > most);
        int disturbed = homes.Count(h => at.Any(w => w.ThingId is "Smith" or "Kiln" && Relates(w.Spot, h.Spot, "noise", 450) || w.ThingId == "Kiln" && Relates(w.Spot, h.Spot, "smoke", 0)));
        return new(Far("Well") + Far("Market") + Far("Field"), disturbed, homes.Count(h => h.Later), at.Length);
    }

    // Twelve pieces of land with twenty things each. If the plan and the one-by-one village were equally good, twelve out of twelve would happen once in 4,096 times.
    private static void BetterTogether()
    {
        using var game = Founders("ada"); long daily = 0, dailySingle = 0; int better = 0, slowest = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            var land = new Land(seed); var watch = Stopwatch.StartNew(); var plan = game.PlanPlaces(new(["ada"], Village, land.Spots)); slowest = Math.Max(slowest, (int)watch.ElapsedMilliseconds); var single = OneByOne(game, ["ada"], land);
            long whole = game.PlanPlaces(new(["ada"], [.. Village.Select(t => t with { Count = 0, Later = null })], land.Spots) { Stands = [.. single.Where(t => t.OptionId != null).Select(t => new PlanStand(t.ThingId, t.OptionId!))] }).Score;
            var (life, then) = (LifeIn(land, plan.Things), LifeIn(land, single)); if (plan.Score > whole && life.Placed >= then.Placed && life.Later >= then.Later) better++; daily += life.Daily; dailySingle += then.Daily;
        }
        Require(better == 12, $"Planned together is better on {better} of 12."); Require(daily < dailySingle, $"Ways every day: {daily} ticks, and {dailySingle} one by one.");
    }

    // The same rules without a village: a pier needs deep water, the fish market wants to be at the pier, the inn likes the sea but not the smell of the market, and the warehouses stand along the way to the pier, wherever there's room.
    private static void TheHarbor()
    {
        using var game = EngineSession.Connect(new(1, "harbor", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.BindActor(new("ada", "ada", "person"));
        game.DefineRubric(new("pier", 1) { Limits = [new("depth", Min: 5)], Weights = [new("depth", 1)] }); game.DefineRubric(new("market", 1) { Limits = [new("depth", Max: 0)], Ways = [new() { Kind = "Pier", Points = -10, Max = 3 }] });
        game.DefineRubric(new("inn", 1) { Limits = [new("depth", Max: 0)], Relations = [new("smell") { Incoming = true, Kind = "FishMarket", Points = -1, Max = 200 }, new("sees") { SiteId = "sea", Points = 1 }] }); game.DefineRubric(new("store", 1) { Limits = [new("depth", Max: 0)], Ways = [new() { Kind = "Pier", Points = -5 }] });
        // A quay with ten places from west to east. The water off the third and the eighth is deep, and only from the seventh on one sees the sea.
        PlaceOption Quay(int i) => new($"q{i}") { Attributes = new() { ["depth"] = 0 }, Ways = i < 9 ? [new($"q{i + 1}", 1)] : null, Relations = [.. Enumerable.Range(0, 10).Where(o => o != i && Math.Abs(o - i) < 3).Select(o => new SiteRelation("smell", $"q{o}", 900 - 300 * Math.Abs(o - i))), .. i > 6 ? new[] { new SiteRelation("sees", "sea", 500) } : []] };
        PlaceOption[] spots = [.. Enumerable.Range(0, 10).Select(Quay), new("w2") { Attributes = new() { ["depth"] = 7 }, Ways = [new("q2", 1)] }, new("w7") { Attributes = new() { ["depth"] = 9 }, Ways = [new("q7", 1)] }, new("w5") { Attributes = new() { ["depth"] = 3 }, Ways = [new("q5", 1)] }];
        PlanThing[] things = [new("Pier") { RubricId = "pier" }, new("FishMarket") { RubricId = "market" }, new("Inn") { RubricId = "inn" }, new("Store") { RubricId = "store", Count = 3 }];
        var plan = game.PlanPlaces(new(["ada"], things, spots)); string At(string thing) => plan.Things.Single(t => t.ThingId == thing).OptionId ?? "";
        // The deepest water is at the seventh place, right where one sees the sea. A market there would leave the inn without a view, because it's too close from every place that has one. So the pier takes the other deep water, and everybody gets what matters to them.
        Require(At("Pier") == "w2" && At("FishMarket") == "q2" && At("Inn") is "q7" or "q8" or "q9" && plan.Things.All(t => t.OptionId != null), $"The harbor: {Where(plan)}"); Require(plan.Things.Single(t => t.ThingId == "Inn").Reasons is [{ Kind: "relationTo", Id: "sees" }, ..], $"Why? {JsonSerializer.Serialize(plan.Things)}");
        // It's better than the best I could think of by hand: the pier at the deepest water, and the market moved over by one.
        PlacePlan Hand(params string[] at) => game.PlanPlaces(new(["ada"], [.. things.Select(t => t with { Count = 0 })], spots) { Stands = [new("Pier", at[0]), new("FishMarket", at[1]), new("Inn", at[2]), new("Store", at[3]), new("Store", at[4]), new("Store", at[5])] });
        Require(plan.Score > Hand("w7", "q6", "q9", "q7", "q8", "q5").Score && Hand("w7", "q6", "q9", "q7", "q8", "q5").Score > Hand("w7", "q7", "q0", "q6", "q8", "q5").Score + 400, $"{plan.Score} and by hand {Hand("w7", "q6", "q9", "q7", "q8", "q5").Score}, {Hand("w7", "q7", "q0", "q6", "q8", "q5").Score}.");
    }

    // Two villages on the same land. Founders who love a view build higher up than those who don't, and if both kinds plan together, they meet somewhere between.
    private static void WhoFoundsIt()
    {
        long Height(params int[] view)
        {
            string[] who = [.. view.Select((_, i) => $"p{i}")]; using var game = Founders(who); for (int i = 0; i < view.Length; i++) game.SetCharacter(new(who[i], 1) { Leanings = new() { ["view"] = view[i] } });
            long sum = 0; for (int seed = 1; seed <= 4; seed++) { var land = new Land(seed); sum += game.PlanPlaces(new(who, Village, land.Spots)).Things.Where(t => t.ThingId == "Home" && t.OptionId != null).Sum(t => (long)land.Height[Land.Index(t.OptionId!)]); }
            return sum;
        }
        var (low, both, high) = (Height(-100), Height(-100, 100), Height(100)); Require(low < both && both < high, $"Homes of those who don't care for a view stand at {low}, with both at {both}, and of those who love it at {high}.");
        // Who's named first doesn't matter.
        Require(Height(100, -100) == both, "The order of the founders counts.");
    }

    // They all want the same, but everybody has another idea of what's nice. So another founder mostly means another village, alone or next to Ada.
    private static void EverybodyHasASay()
    {
        string[] all = [.. Enumerable.Range(0, 10).Select(i => $"with{i}")]; using var game = Founders(["ada", .. all]);
        int Villages(Land land, Func<string, string[]> who) => all.Select(other => Where(game.PlanPlaces(new(who(other), Village, land.Spots)))).Distinct().Count();
        var lands = Enumerable.Range(1, 4).Select(seed => new Land(seed)).ToArray(); int[] alone = [.. lands.Select(l => Villages(l, other => [other]))], withAda = [.. lands.Select(l => Villages(l, other => ["ada", other]))];
        Require(alone.Sum() >= 36 && withAda.Sum() >= 30, $"Different villages by ten founders: {string.Join(" ", alone)}. By ten with Ada: {string.Join(" ", withAda)}.");
    }

    /// <summary>A street with places in a row, one tick from each to the next.</summary>
    private static PlaceOption[] Street(int many, Func<int, PlaceOption, PlaceOption>? with = null) => [.. Enumerable.Range(0, many).Select(i => { var spot = new PlaceOption($"s{i}") { Ways = i + 1 < many ? [new($"s{i + 1}", 1)] : null, Relations = [.. Enumerable.Range(0, many).Where(o => o != i).Select(o => new SiteRelation("noise", $"s{o}", 1_000 / (1 + Math.Abs(o - i))))] }; return with?.Invoke(i, spot) ?? spot; })];
    private static EngineSession Street()
    {
        var game = EngineSession.Connect(new(1, "street", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.BindActor(new("ada", "ada", "person"));
        game.DefineRubric(new("home", 1) { Ways = [new() { Kind = "Well", Points = -10 }], Relations = [new("noise") { Incoming = true, Kind = "Forge", Max = 250 }] }); game.DefineRubric(new("forge", 1) { Ways = [new() { Kind = "Well", Points = -5 }] }); game.DefineRubric(new("well", 1) { Ways = [new() { Kind = "Home", Points = -10 }] });
        return game;
    }

    // What stands there stays where it is, and what comes later respects it: the forge keeps away from the homes, although it has no rule about them itself.
    private static void WhatStandsStays()
    {
        using var game = Street(); PlanThing[] things = [new("Home") { RubricId = "home", Count = 0 }, new("Well") { RubricId = "well", Count = 0 }, new("Forge") { RubricId = "forge" }]; PlanStand[] stands = [new("Home", "s2"), new("Home", "s4"), new("Well", "s3")];
        var plan = game.PlanPlaces(new(["ada"], things, Street(10)) { Stands = stands }); Require(plan.Things is [{ ThingId: "Forge", OptionId: "s7", Score: -20 }] && plan.Score == -50, $"The forge goes as near as the homes allow: {Where(plan)} {plan.Score}");
        // Where there's no such place, it gets none. A home that has been too loud all along changes nothing about that for others.
        Require(game.PlanPlaces(new(["ada"], things, Street(7)) { Stands = stands }).Things is [{ OptionId: null, Blocker: "limits" }], "No room for the forge.");
        Require(game.PlanPlaces(new(["ada"], [things[0], things[1] with { Count = 1 }, things[2] with { Count = 0 }], Street(6)) { Stands = [new("Home", "s0"), new("Forge", "s1")] }).Things is [{ ThingId: "Well", OptionId: "s2" }], "A loud home gets its well as well.");
        // One more home finds the place that's left, as far from the forge as it has to be.
        Require(game.PlanPlaces(new(["ada"], [things[0] with { Count = 1 }, things[1], things[2] with { Count = 0 }], Street(10)) { Stands = [.. stands, new("Forge", "s7")] }).Things is [{ OptionId: "s1", Score: -20 }], "Next to the others, and not on the side of the forge.");
    }

    // The best places are for what's needed now. What comes later gets its place in the same plan, and what's needed now leaves it free.
    private static void RoomForLater()
    {
        using var game = Street(); PlanThing[] Things(int? later) => [new("Home") { RubricId = "home", Count = 2, Later = later }, new("Forge") { RubricId = "forge" }]; PlanThing well = new("Well") { RubricId = "well", Count = 0 };
        var plan = game.PlanPlaces(new(["ada"], [.. Things(2), well], Street(8)) { Stands = [new("Well", "s1")] }); var homes = plan.Things.Where(t => t.ThingId == "Home").ToArray();
        Require(homes is [{ Later: null, Score: -10 }, { Later: null, Score: -10 }, { Later: true, Score: -20 }, { Later: true, Blocker: "limits" }] || homes.Where(h => h.Later == true).All(h => h.OptionId != null), $"Homes: {Where(plan)}");
        Require(homes.Where(h => h.Later == null).Min(h => h.Score) >= (homes.Where(h => h.Later == true && h.OptionId != null).Max(h => h.Score) ?? long.MinValue), "Those that are needed now stand better."); Require(plan.Things.Count(t => t.Later == true) == 2 && game.PlanPlaces(new(["ada"], [.. Things(null), well], Street(8)) { Stands = [new("Well", "s1")] }).Things.All(t => t.Later == null), "Later only where it was asked for.");
    }

    // Two spots that overlap can't both be used, whichever of them says so. What stands there blocks as well.
    private static void NowBeforeLater()
    {
        // Everybody hears the forge everywhere. The two homes that may come one day would be better off without it, but it's needed now.
        using var game = Street(); game.DefineRubric(new("calm", 1) { Relations = [new("noise") { Incoming = true, Kind = "Forge", Max = 300 }] });
        PlaceOption[] spots = [.. Enumerable.Range(0, 3).Select(i => new PlaceOption($"s{i}") { Relations = [.. Enumerable.Range(0, 3).Where(o => o != i).Select(o => new SiteRelation("noise", $"s{o}", 500))] })];
        var plan = game.PlanPlaces(new(["ada"], [new("Home") { RubricId = "calm", Count = 0, Later = 2 }, new("Forge")], spots)); Require(Where(plan) == "Home@limits Home@limits Forge@s0", $"The forge is needed: {Where(plan)}");
        // If the homes are needed now as well, one thing gives way instead of two.
        plan = game.PlanPlaces(new(["ada"], [new("Home") { RubricId = "calm", Count = 2 }, new("Forge")], spots)); Require(plan.Things.Where(t => t.ThingId == "Home").All(t => t.OptionId != null) && plan.Things[^1].Blocker == "limits", $"The forge gives way: {Where(plan)}");
        plan = game.PlanPlaces(new(["ada"], [new("Forge"), new("Home") { RubricId = "calm", Count = 2 }], spots)); Require(plan.Things[0].Blocker == "limits" && plan.Things[1..].All(t => t.OptionId != null), $"The forge gives way, even if it's named first: {Where(plan)}");
        // What stands there within its limits is safe from two forges, too, though it wouldn't help to take away only one of them.
        plan = game.PlanPlaces(new(["ada"], [new("Home") { RubricId = "calm", Count = 0 }, new("Forge") { Count = 2 }], spots) { Stands = [new("Home", "s1")] }); Require(Where(plan) == "Forge@limits Forge@limits", $"The home was there first: {Where(plan)}");
    }

    // The barn needs a forge nearby, and the home can't stand one. That it would help the barn is no reason to disturb the home.
    private static void HelpIsNoExcuse()
    {
        using var game = Street(); game.DefineRubric(new("calm", 1) { Relations = [new("noise") { Incoming = true, Kind = "Forge", Max = 300 }] }); game.DefineRubric(new("busy", 1) { Ways = [new() { Kind = "Forge", Max = 5 }] });
        PlaceOption[] spots = Street(4, (i, s) => s with { Relations = [.. Enumerable.Range(0, 4).Where(o => o != i).Select(o => new SiteRelation("noise", $"s{o}", 500))] }); PlanStand home = new("Home", "s0"), barn = new("Barn", "s1");
        PlacePlan With(params PlanStand[] stands) => game.PlanPlaces(new(["ada"], [new("Forge"), new("Home") { RubricId = "calm", Count = 0 }, new("Barn") { RubricId = "busy", Count = 0 }], spots) { Stands = stands });
        Require(With(barn).Things.Single().OptionId != null, "Setup: the barn alone gets its forge."); Require(Where(With(home, barn)) == "Forge@limits", $"Not next to the home: {Where(With(home, barn))}");
    }

    // The place in the middle is the best, but whoever takes it needs all three. Then there's nothing left for the other one.
    private static void RoomForBoth()
    {
        using var game = Street(); game.DefineRubric(new("view", 1) { Weights = [new("view", 10)] });
        PlaceOption[] spots = Street(3, (i, s) => s with { Attributes = new() { ["view"] = i == 1 ? 90 : 0 }, Blocks = i == 1 ? ["s0", "s2"] : null }); PlanThing[] both = [new("Manor") { RubricId = "view" }, new("Shed")];
        Require(Where(game.PlanPlaces(new(["ada"], both[..1], spots))) == "Manor@s1", "Alone it takes the middle."); var plan = game.PlanPlaces(new(["ada"], both, spots)); Require(plan.Things.All(t => t.OptionId is "s0" or "s2"), $"Room for both: {Where(plan)}");
    }

    // The houses cover several squares each, and from the middle one sees the most. If the first one stood there, there wouldn't be room for all of them.
    private static void HousesInAField()
    {
        using var game = Street(); game.DefineRubric(new("view", 1) { Weights = [new("view", 10)] });
        foreach (var (wide, high, size) in new[] { (4, 2, 2), (4, 4, 2), (6, 4, 2), (6, 6, 2), (6, 6, 3), (8, 8, 2), (9, 6, 3) })
        {
            var corners = Enumerable.Range(0, wide - size + 1).SelectMany(x => Enumerable.Range(0, high - size + 1).Select(y => (x, y))).ToArray(); int room = wide / size * (high / size);
            PlaceOption[] spots = [.. corners.Select(a => new PlaceOption($"{a.x}-{a.y}") { Attributes = new() { ["view"] = 100 - 5 * (Math.Abs(2 * a.x - wide + size) + Math.Abs(2 * a.y - high + size)) }, Blocks = [.. corners.Where(b => b != a && Math.Abs(b.x - a.x) < size && Math.Abs(b.y - a.y) < size).Select(b => $"{b.x}-{b.y}")] })];
            var plan = game.PlanPlaces(new(["ada"], [new("House") { RubricId = "view", Count = room }], spots)); Require(plan.Things.All(t => t.OptionId != null), $"{wide} by {high} has room for {room} houses of {size} by {size}: {Where(plan)}");
            Require(game.PlanPlaces(new(["ada"], [new("House") { RubricId = "view" }], spots)).Things.Single() is { Score: 1_000 } or { Score: 950 } or { Score: 900 }, "One alone stands in the middle.");
        }
        // A manor can stand in three places, and there each of them takes up everything. Or it can stand at the side.
        string[] large = ["l0", "l1", "l2"], small = ["s0", "s1"]; PlaceOption[] yard = [.. large.Select(l => new PlaceOption(l) { Attributes = new() { ["view"] = 9 }, Blocks = [.. large.Concat(small).Where(o => o != l)] }), .. small.Select(s => new PlaceOption(s))];
        var both = game.PlanPlaces(new(["ada"], [new("Manor") { RubricId = "view" }, new("Shed")], yard)); Require(both.Things.All(t => t.OptionId is "s0" or "s1"), $"A manor and a shed: {Where(both)}");
    }

    // Three lines are about what one sees from there. The river counts most by itself, but all in all it's a bad view. So it's one of the other two that explains it.
    private static void WhyThere()
    {
        using var game = Street(); game.DefineRubric(new("view", 1) { Relations = [new("sees") { Kind = "river", Points = 5 }, new("sees") { Kind = "ruin", Points = -3 }, new("sees") { Kind = "swamp", Points = -4 }] });
        PlaceOption[] spots = [new("here") { Relations = [new("sees", "a", 100), new("sees", "b", 100), new("sees", "c", 100)] }, new("a") { Kinds = ["river"] }, new("b") { Kinds = ["ruin"] }, new("c") { Kinds = ["swamp"] }];
        var plan = game.PlanPlaces(new(["ada"], [new("Hut") { RubricId = "view", Count = 0 }, new("Stone") { Count = 3 }], spots) { Stands = [new("Hut", "here")] }); Require(plan.Score == -200, $"Setup: {plan.Score}.");
        var hut = game.PlanPlaces(new(["ada"], [new("Hut") { RubricId = "view" }, new("Stone") { Count = 0 }], spots) { Stands = [new("Stone", "a"), new("Stone", "b"), new("Stone", "c")], Explain = true }).Things.Single(); var asked = game.ChoosePlace(new("ada", "view") { Options = spots, Explain = true }).Places!.Single(p => p.Id == "here");
        Require(hut.Parts is [{ Kind: "relationTo", Id: "sees", Points: -200, Other: "c" }] && asked.Parts is [{ Points: -200, Other: "c" }], $"The swamp: {JsonSerializer.Serialize(hut)} {JsonSerializer.Serialize(asked)}");
    }

    // Of all that somebody sees from there, the plan names the same place as choosePlace, also if it's no spot, and if two of them count the same.
    private static void WhoseItIs()
    {
        PlaceOption[] spots = [new("hill") { Relations = [new("sees", "road", 100), new("sees", "sea", 100), new("sees", "fountain", 100)] }, new("fountain") { Kinds = ["well"] }];
        foreach (var (lines, whose) in new (RubricRelation[], string)[] {
            ([new("sees") { SiteId = "road", Points = 5 }, new("sees") { Kind = "well", Points = 5 }], "fountain"), ([new("sees") { SiteId = "road", Points = 5 }, new("sees") { SiteId = "sea", Points = 4 }, new("sees") { Kind = "well", Points = 6 }], "fountain"),
            ([new("sees") { SiteId = "road", Points = 5 }, new("sees") { SiteId = "sea", Points = 7 }, new("sees") { Kind = "well", Points = 6 }], "sea"), ([new("sees") { SiteId = "road", Points = 5 }, new("sees") { SiteId = "sea", Points = 5 }], "road") })
        {
            using var game = Street(); game.DefineRubric(new("view", 1) { Relations = lines }); PlaceReason[] told = game.PlanPlaces(new(["ada"], [new("Hut") { RubricId = "view" }, new("Stone")], spots) { Stands = [new("Stone", "fountain")], Explain = true }).Things[0].Parts!, asked = game.ChoosePlace(new("ada", "view") { Options = spots, Explain = true }).Places!.Single(p => p.Id == "hill").Parts;
            Require(told is [{ Other: var one }] && one == whose && asked is [{ Other: var two }] && two == whose, $"It's the {whose}: {JsonSerializer.Serialize(told)} {JsonSerializer.Serialize(asked)}");
        }
        // Whatever is there counts, and only the sea is.
        using var alone = Street(); alone.DefineRubric(new("view", 1) { Relations = [new("sees") { Points = 1 }] }); var only = alone.PlanPlaces(new(["ada"], [new("Hut") { RubricId = "view" }], [new("hill") { Relations = [new("sees", "sea", 100)] }]) { Explain = true }).Things.Single();
        Require(only.Parts is [{ Points: 100, Other: "sea" }], $"The sea: {JsonSerializer.Serialize(only)}");
    }

    // Ada likes gardens. There's one in the east already, and the west has the better view. Her hut goes to the garden. A garden of her own is one wherever it is, so it goes where the view is. It's the same as asking about each place once it stands.
    private static void WhatTheyLike()
    {
        foreach (var (thing, kinds, where) in new (string, string[]?, string)[] { ("hut", null, "east"), ("garden", null, "west"), ("yard", ["garden"], "west") })
        {
            using var game = Street(); game.SetCharacter(new("ada", 1) { Likings = new() { ["garden"] = 100 } }); game.DefineRubric(new("nice", 1) { Kinds = 50, Weights = [new("view", 1)] });
            PlaceOption[] spots = [new("east") { Kinds = ["garden"], Attributes = new() { ["view"] = 10 } }, new("west") { Attributes = new() { ["view"] = 30 } }]; var plan = game.PlanPlaces(new(["ada"], [new(thing) { RubricId = "nice", Kinds = kinds }], spots) { Explain = true }).Things.Single();
            var built = game.ChoosePlace(new("ada", "nice") { Options = [.. spots.Select(s => s.OptionId == plan.OptionId ? s with { Kinds = [.. (s.Kinds ?? []).Union((kinds ?? []).Append(thing))] } : s)], Explain = true }).Places!.Single(p => p.Id == plan.OptionId);
            Require(plan.OptionId == where && plan.Score == built.Score && plan.Reasons is [{ Id: var why }] && why == (where == "east" ? "garden" : "view"), $"A {thing}: {JsonSerializer.Serialize(plan)}, and once it stands {JsonSerializer.Serialize(built)}");
        }
    }

    // Nobody plans to live next to somebody they know to have left for good. As long as rubrics ask for friends, that takes news. Before that, everybody knows at once.
    private static void WhoIsGone()
    {
        foreach (var (leaves, knows) in new[] { (false, false), (true, false), (true, true) })
        {
            using var game = EngineSession.Connect(new(1, "gone", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"])); foreach (string who in new[] { "ada", "ben" }) game.BindActor(new(who, who, "person"));
            game.RecordSocial(new("bond", 0, "ada", "bond", "ben") { Affinity = 50 }); void Leave() => game.RecordSocial(new("exit", 0, "ben", "exit")); if (knows) Leave();
            game.DefineRubric(new("near", 1) { Peers = 100 }); if (leaves && !knows) Leave(); string plan = Where(game.PlanPlaces(new(["ada"], [new("Hut") { RubricId = "near" }], [new("east"), new("west") { Peers = ["ben"] }])));
            Require(plan == (knows ? "Hut@east" : "Hut@west"), $"Ben has left {leaves}, and Ada knows {knows}: {plan}");
        }
    }

    // As many things, places and rules as a question can have. They'd go on improving it for minutes, so they stop at some point.
    private static void ThereIsAnEnd()
    {
        var dice = new Random(5); using var game = Street(); string[] kinds = [.. Enumerable.Range(0, 16).Select(i => $"k{i}")];
        for (int k = 0; k < 32; k++) game.DefineRubric(new($"r{k}", 1) { Relations = [.. Enumerable.Range(0, 32).Select(i => new RubricRelation($"n{k % 2}") { Incoming = i % 2 == 0 ? true : null, Kind = kinds[i / 2], Points = dice.Next(-9, 10) })], Ways = [.. kinds.Select(k => new RubricWay { Kind = k, Points = dice.Next(-90, 91) })] });
        PlaceOption[] spots = [.. Enumerable.Range(0, 512).Select(i => new PlaceOption($"s{i}") { Ways = [.. Enumerable.Range(1, 8).Select(j => (i + j * j) % 512).Distinct().Select(o => new PlaceWay($"s{o}", dice.Next(1, 30)))], Relations = [.. Enumerable.Range(1, 32).Select(j => new SiteRelation($"n{j % 2}", $"s{(i + j) % 512}", dice.Next(1, 1_001)))] })];
        var clock = Stopwatch.StartNew(); var plan = game.PlanPlaces(new(["ada"], [.. Enumerable.Range(0, 32).Select(k => new PlanThing($"t{k}") { RubricId = $"r{k}", Kinds = kinds, Count = 2 })], spots));
        Require(plan.Things.All(t => t.OptionId != null) && clock.Elapsed.TotalSeconds < 60, $"64 things on 512 spots: {clock.Elapsed}, {plan.Score}.");
    }

    private static void WhatBlocksWhat()
    {
        using var game = Street(); PlanThing[] three = [new("Shed") { Count = 3 }];
        foreach (bool back in new[] { false, true })
        {
            var spots = Street(5, (i, s) => s with { Blocks = back ? i > 0 ? [$"s{i - 1}"] : null : i < 4 ? [$"s{i + 1}"] : null }); var plan = game.PlanPlaces(new(["ada"], three, spots)); Require(Where(plan) == "Shed@s0 Shed@s2 Shed@s4", $"Every other one: {Where(plan)}");
            var tight = game.PlanPlaces(new(["ada"], three, spots) { Stands = [new("Shed", "s1")] }); Require(tight.Things.Count(t => t.OptionId != null) == 1 && tight.Things.Where(t => t.OptionId != null).All(t => t.OptionId is "s3" or "s4") && tight.Things.Where(t => t.OptionId == null).All(t => t.Blocker == "room"), $"One stands at s1: {Where(tight)}");
        }
    }

    // It says what's in the way: its limits, or that everything's taken.
    private static void NoPlaceForIt()
    {
        using var game = Street(); game.DefineRubric(new("wet", 1) { Limits = [new("water", Min: 5)] }); PlaceOption[] spots = Street(3, (i, s) => s with { Attributes = new() { ["water"] = i == 0 ? 9 : 0 } });
        Require(Where(game.PlanPlaces(new(["ada"], [new("Mill") { RubricId = "wet", Count = 2 }], spots))) == "Mill@s0 Mill@room", "One place at the water."); Require(Where(game.PlanPlaces(new(["ada"], [new("Mill") { RubricId = "wet" }], Street(3)))) == "Mill@limits", "Nobody knows of water here.");
        // The mill can only be at the water. The shed doesn't care, and it's named first, but it doesn't take the only place.
        Require(Where(game.PlanPlaces(new(["ada"], [new("Shed"), new("Mill") { RubricId = "wet" }], spots))) == "Shed@s1 Mill@s0", "The mill comes first.");
    }

    private static void Refused()
    {
        using var game = Street(); PlaceOption[] spots = Street(3); PlacePlanQuery fine = new(["ada"], [new("Shed")], spots); void No(string why, PlacePlanQuery query) => Refuse(why, () => game.PlanPlaces(query)); Require(game.PlanPlaces(fine).Things is [{ OptionId: "s0" }], "Setup: a fine question.");
        No("Name the actors", fine with { ActorIds = null! }); No("", fine with { ActorIds = [] }); No("", fine with { ActorIds = ["eve"] }); No("", fine with { ActorIds = ["ada", "ada"] }); No("", fine with { ActorIds = [.. Enumerable.Range(0, 17).Select(i => $"p{i}")] });
        No("1 to 32 things", fine with { Things = [] }); No("1 to 32 things", fine with { Things = null! }); No("1 to 32 things", fine with { Things = [.. Enumerable.Range(0, 33).Select(i => new PlanThing($"t{i}"))] }); No("can't be negative", fine with { Things = [new("Shed") { Count = -1 }] }); No("can't be negative", fine with { Things = [new("Shed") { Later = -1 }] });
        No("up to 64 things", fine with { Things = [new("Shed") { Count = 60, Later = 5 }] }); No("up to 64 things", fine with { Things = [new("Shed") { Count = int.MaxValue, Later = int.MaxValue }] }); No("Name each thing once", fine with { Things = [new("Shed"), new("Shed")] }); No("Unknown rubric 'moon'", fine with { Things = [new("Shed") { RubricId = "moon" }] }); No("", fine with { Things = [new(" ")] }); No("", fine with { Things = [new("Shed") { Kinds = [" "] }] }); No("", fine with { Things = [null!] });
        No("1 to 512 spots", fine with { Spots = [] }); No("1 to 512 spots", fine with { Spots = null! }); No("1 to 512 spots", fine with { Spots = [.. Enumerable.Range(0, 513).Select(i => new PlaceOption($"x{i}"))] }); No("own ID", fine with { Spots = [new("a"), new("a")] }); No("", fine with { Spots = [null!] });
        No("only block another spot", fine with { Spots = [new("a") { Blocks = ["a"] }] }); No("only block another spot", fine with { Spots = [new("a") { Blocks = ["moon"] }] }); No("say something different about 'noise'", fine with { Spots = [new("a") { Relations = [new("noise", "b", 5)] }, new("b") { Relations = [new("noise", "a", 6) { Incoming = true }] }] });
        foreach (var stand in new[] { new PlanStand("Barn", "s0"), new("Shed", "moon"), new("Shed", null!), new(null!, "s0") }) No("has to be one of the things", fine with { Stands = [stand] }); No("on a spot of its own", fine with { Stands = [new("Shed", "s0"), new("Shed", "s0")] }); No("", fine with { Stands = [null!] });
        Require(game.PlanPlaces(fine with { Spots = [.. Enumerable.Range(0, 512).Select(i => new PlaceOption($"x{i}"))], Things = [new("Shed") { Count = 64 }] }).Things.All(t => t.OptionId != null), "64 sheds on 512 spots.");
        // Different relations are what takes up most of the memory.
        for (int k = 0; k < 3; k++) game.DefineRubric(new($"many{k}", 1) { Relations = [.. Enumerable.Range(0, k == 2 ? 1 : 32).Select(i => new RubricRelation($"n{k}-{i}") { Points = 1 })] });
        PlanThing[] many = [.. Enumerable.Range(0, 3).Select(k => new PlanThing($"m{k}") { RubricId = $"many{k}" })]; No("up to 64 different relations", fine with { Things = many }); Require(game.PlanPlaces(fine with { Things = many[..2] }).Things.All(t => t.OptionId != null), "64 of them are fine.");
        // If both ends say the same, that's fine.
        Require(game.PlanPlaces(fine with { Spots = [new("a") { Relations = [new("noise", "b", 5)] }, new("b") { Relations = [new("noise", "a", 5) { Incoming = true }] }] }).Things is [{ OptionId: "a" }], "Both say the same.");
    }

    // It's a question. The world is the same afterwards, and the same question gets the same answer.
    private static void NothingChanges()
    {
        using var game = Founders("ada", "ben"); var land = new Land(3); byte[] before = game.ExportCheckpointBytes(); string first = JsonSerializer.Serialize(game.PlanPlaces(new(["ada", "ben"], Village, land.Spots) { Explain = true }));
        Require(first == JsonSerializer.Serialize(game.PlanPlaces(new(["ada", "ben"], Village, land.Spots) { Explain = true })) && before.AsSpan().SequenceEqual(game.ExportCheckpointBytes()), "Asking changed something.");
    }

    /// <summary>Compares whole plans with one building after the other on many lands, and draws the first few. LANDS=1-101 says which, ROOM=9 how wide they are, MAPS=20 how many maps.</summary>
    internal static void Show()
    {
        int[] range = [.. (Environment.GetEnvironmentVariable("LANDS") ?? "1-101").Split('-').Select(int.Parse)]; int maps = int.Parse(Environment.GetEnvironmentVariable("MAPS") ?? "3"), room = int.Parse(Environment.GetEnvironmentVariable("ROOM") ?? $"{Land.Side}");
        var rows = new (Life Whole, Life Single, long Score, long ScoreSingle, string Map)[range[1] - range[0]];
        Parallel.For(0, rows.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            using var game = Founders("ada"); var land = new Land(range[0] + i, room); var plan = game.PlanPlaces(new(["ada"], Village, land.Spots)); var single = OneByOne(game, ["ada"], land);
            long score = game.PlanPlaces(new(["ada"], [.. Village.Select(t => t with { Count = 0, Later = null })], land.Spots) { Stands = [.. single.Where(t => t.OptionId != null).Select(t => new PlanStand(t.ThingId, t.OptionId!))] }).Score;
            string[] Drawn(IEnumerable<PlannedThing> all) => land.Map(all.Where(t => t.OptionId != null).Select(t => (t.ThingId, t.OptionId!, t.Later == true))).Split('\n');
            rows[i] = (LifeIn(land, plan.Things), LifeIn(land, single), plan.Score, score, i < maps ? $"Land {range[0] + i}: together ({plan.Score} points), and one after the other ({score})\n{string.Join("\n", Drawn(plan.Things).Zip(Drawn(single)).Select(p => $"{p.First}     {p.Second}"))}" : "");
        });
        foreach (var row in rows.Take(maps)) Console.WriteLine(row.Map);
        void Row(string what, Func<Life, long> of, bool less) => Line(what, [.. rows.Select(r => (of(r.Whole), of(r.Single)))], less);
        void Line(string what, (long Whole, long Single)[] all, bool less)
        {
            int won = all.Count(a => less ? a.Whole < a.Single : a.Whole > a.Single), lost = all.Count(a => a.Whole != a.Single) - won, n = won + lost;
            // How often a coin would do at least as well.
            double chance = 0, one = Math.Pow(0.5, n); for (int k = 0; k <= n; k++) { if (k >= won) chance += one; one = one * (n - k) / (k + 1); }
            Console.WriteLine($"{what}: {all.Sum(a => a.Whole)} together, {all.Sum(a => a.Single)} one after the other. Better on {won}, worse on {lost} of {all.Length} lands, by chance {chance:0.0e+0}");
        }
        Line("Points", [.. rows.Select(r => (r.Score, r.ScoreSingle))], less: false); Row("Ticks on the way each day", l => l.Daily, less: true); Row("Homes disturbed by noise or smoke", l => l.Disturbed, less: true);
        Row("Later homes with a place", l => l.Later, less: false); Row("Buildings with a place", l => l.Placed, less: false);
    }
}
