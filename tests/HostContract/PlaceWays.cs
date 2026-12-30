#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#742: how far it is from a place to others, when somebody chooses one.</summary>
internal static class PlaceWaysContract
{
    private const string Ada = "ada", Ben = "ben";

    internal static void Check(string directory)
    {
        foreach (var scene in new[] { AnyMap, ToTheWell, NearestOfAKind, OverWhatIsGone, WhereFriendsLive, ThroughABorder, Lots, OnlyWithinLimits, WhoMindsTheWay, Refused, Saves }) scene(directory);
        Console.WriteLine("PASS: #742 the way counts when somebody chooses a place");
    }

    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static string Text(object? value) => JsonSerializer.Serialize(value);
    private static void Refuse(string expected, Action act)
    {
        string? answer = null;
        try { act(); } catch (ArgumentException ex) { answer = ex.Message; }
        Require(answer?.Contains(expected, StringComparison.Ordinal) == true, $"Expected '{expected}', got '{answer ?? "accepted"}'.");
    }

    /// <summary>Places with roads between them, each in one direction. People go where they've promised to be.</summary>
    private sealed class Land : IDisposable
    {
        internal EngineSession Game;
        private readonly HostManifest manifest; private readonly string slot; private long batch; private int map, promises, version;
        internal long Now => Game.ReadAutonomy(new()).Tick;

        internal Land(string slot, string[] places, (string From, string To, int Ticks)[] roads, Dictionary<string, string[]>? kinds = null)
        {
            this.slot = slot; manifest = new(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social", "regions"]); Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("fun", 100, 0)); Game.DefineResource(new("toy", 1_000_000)); Game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)]));
            foreach (string place in places.Order(StringComparer.Ordinal)) Game.SupplyTarget(new("toy-" + place, "toy", 90_000, 1));
            Game.SetupAutonomy(new([.. places.Select(p => new Site(p, [.. roads.Where(r => r.From == p).Select(r => r.To)], ["toy-" + p]) { Tags = kinds?.GetValueOrDefault(p) })], Retention: 5_000));
            foreach (var (from, to, ticks) in roads) Change("connect", from, to, ticks);
        }

        internal void Change(string kind, string site, string? other = null, int cost = 1) => Require(Game.ReviseHabitat(new(++map, kind, site, other, cost)), "Setup: a change.");
        internal void Person(string who, string home, params string[] groups) { Game.BindActor(new(who, who, "person", Affiliations: groups.Length == 0 ? null : groups)); Game.AddNeed(new(who, "fun", 100)); Game.EnrollActor(new(who, home)); }
        internal void To(long until) { while (Now < until) { long t = Now + 1; while (!Game.AdvanceAutonomy(new(t, 512, ++batch)).CaughtUp) { } } }
        /// <summary>They go there and come home again.</summary>
        internal void Visit(string who, params string[] places)
        {
            foreach (string place in places)
            {
                Require(Game.SetCommitment(new(who, $"go-{++promises}", "guild", 1, "play", Now, Now + 90, 50, "toy-" + place)), "Setup: a promise.");
                bool been = false; for (int i = 0; i < 90 && !been; i++) { To(Now + 1); been = Game.ReadAutonomy(new(who)).Actor!.Place == place; }
                Require(been, $"Setup: {who} never gets to {place}."); To(Now + 90);
            }
        }
        internal PlaceChoice Ask(string who, RubricWay[] ways, params string[] sites) { Game.DefineRubric(new("r", ++version) { Ways = ways }); return Game.ChoosePlace(new(who, "r") { SiteIds = sites.Length == 0 ? null : sites, Explain = true }); }
        internal PlaceChoice Lots(string who, RubricWay[] ways, params PlaceOption[] lots) { Game.DefineRubric(new("r", ++version) { Ways = ways }); return Game.ChoosePlace(new(who, "r") { Options = lots, Explain = true }); }
        internal void Again() { Game.Save(); Game.Dispose(); Game = EngineSession.Connect(manifest, slot); }
        internal void Edited(Action<JsonObject> edit) { Game.Save(); Game.Dispose(); SaveEdits.Refuse(manifest, slot, "Invalid behavior checkpoint.", edit); Game = EngineSession.Connect(manifest, slot); }
        internal string Save() { Game.Save(); return SaveEdits.Read(slot)["behavior"]!.ToJsonString(); }
        public void Dispose() => Game.Dispose();
    }

    // Any map, any roads, and whatever Ada has seen of it. What a way counts is worked out here in the plainest way there is: every road that she knows, as often as it takes.
    private static void AnyMap(string directory)
    {
        int asked = 0, there = 0, never = 0, outside = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var dice = new Random(seed); string[] places = [.. Enumerable.Range(0, 7).Select(i => $"{(char)('a' + dice.Next(26))}{i}").Order(StringComparer.Ordinal)]; string home = places[dice.Next(7)];
            var roads = new Dictionary<(string, string), int>();
            foreach (string p in places) if (p != home) { roads[(home, p)] = dice.Next(1, 20); roads[(p, home)] = dice.Next(1, 20); }
            for (int i = 0; i < 12; i++) { string a = places[dice.Next(7)], b = places[dice.Next(7)]; if (a != b) roads.TryAdd((a, b), dice.Next(1, 9)); }
            var kinds = places.Where(_ => dice.Next(3) == 0).ToDictionary(p => p, _ => new[] { "well" });
            using var land = new Land(Path.Combine(directory, $"map-{seed}.sim"), places, [.. roads.Select(r => (r.Key.Item1, r.Key.Item2, r.Value))], kinds);
            land.Person(Ada, home); land.Person(Ben, places[dice.Next(7)]); land.Game.RecordSocial(new("likes", 0, Ada, "bond", Ben) { Affinity = 40 }); land.To(1); land.Visit(Ada, [.. places.Where(p => p != home && dice.Next(2) == 0)]); if (seed % 4 == 0) land.Again();
            var seen = land.Game.ReadAutonomy(new(Ada)).Actor!.Sightings.Select(s => s.SiteId).ToHashSet();
            string ben = land.Game.ReadAutonomy(new(Ben)).Actor!.Profile.Home;
            var far = places.ToDictionary(p => p, p => places.ToDictionary(q => q, q => p == q ? 0 : seen.Contains(p) && roads.TryGetValue((p, q), out int t) ? t : 1_000));
            foreach (string over in places) foreach (string p in places) foreach (string q in places) far[p][q] = Math.Min(far[p][q], far[p][over] + far[over][q]);
            string target = places[dice.Next(7)]; int points = dice.Next(-9, 10) is var x && x == 0 ? 1 : x; int? max = dice.Next(3) == 0 ? dice.Next(40) : null, min = max == null && dice.Next(3) == 0 ? dice.Next(9) : null;
            foreach (var (way, goals) in new[] { (new RubricWay { SiteId = target }, new[] { target }), (new() { Kind = "well" }, [.. seen.Where(kinds.ContainsKey)]), (new() { Peers = true }, [ben]) })
            {
                var got = land.Ask(Ada, [way with { Points = points, Min = min, Max = max }]); asked++;
                var wanted = seen.Order(StringComparer.Ordinal).Select(p => (Id: p, Best: goals.Where(g => g != p && far[p][g] < 1_000).Select(g => (Ticks: far[p][g], g)).OrderBy(g => g.Ticks).ThenBy(g => g.g, StringComparer.Ordinal).Append((Ticks: 1_000, "")).First()))
                    .Where(p => !(p.Best.Ticks > max) && !(p.Best.Ticks < min)).ToArray();
                there += wanted.Count(w => w.Best.Ticks < 1_000); never += wanted.Count(w => w.Best.Ticks == 1_000); outside += seen.Count - wanted.Length;
                string mine = string.Join(" ", wanted.Select(w => $"{w.Id}:{w.Best.Ticks * points}{w.Best.Item2}")), theirs = string.Join(" ", (got.Places ?? []).OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => $"{p.Id}:{p.Score}{p.Parts.SingleOrDefault()?.Other}"));
                Require(mine == theirs, $"Map {seed}, {Text(way)}, {points} points, {min} to {max}: {theirs} instead of {mine}.");
            }
        }
        Require(asked == 180 && there > 200 && never > 40 && outside > 60, $"Setup: {there} ways, {never} times there's none, and {outside} places outside the limits.");
    }

    // The road to the well is long, and there's a shorter way that Ada hasn't seen yet.
    private static void ToTheWell(string directory)
    {
        using var land = new Land(Path.Combine(directory, "well.sim"), ["camp", "lane", "lot", "well"], [("camp", "lot", 2), ("lot", "camp", 2), ("camp", "well", 9), ("well", "camp", 9), ("lot", "lane", 1), ("lane", "lot", 1), ("lane", "well", 1), ("well", "lane", 1)]);
        land.Person(Ada, "camp"); land.To(1); land.Visit(Ada, "lot"); RubricWay[] ways = [new() { SiteId = "well", Points = -10 }];
        Require(land.Ask(Ada, ways, "lot", "camp") is { Choice: "camp", Score: -90, Reasons: [{ Kind: "waySite", Id: "well", Points: 10, Other: "well" }] } first && first.Places!.Single(p => p.Id == "lot").Score == -110, $"Over the camp: {Text(land.Ask(Ada, ways, "lot", "camp"))}");
        land.Visit(Ada, "lane"); Require(land.Ask(Ada, ways, "lot", "camp") is { Choice: "lot", Score: -20 }, $"Now she knows the lane: {Text(land.Ask(Ada, ways, "lot", "camp"))}");
        // The lane is closed while she's away. She only finds out when she's there again.
        land.Change("disconnect", "lane", "well"); Require(land.Ask(Ada, ways, "lot", "camp").Score == -20, "She can't know that."); land.Visit(Ada, "lane"); Require(land.Ask(Ada, ways, "lot", "camp") is { Choice: "camp", Score: -90 }, "She has seen that it's closed.");
        Require(land.Ask(Ada, [new() { SiteId = "moon", Points = -10 }], "lot", "camp") is { Score: -10_000, Reasons: [] }, "Nobody has heard of the moon, so it's as far as it gets from everywhere.");
    }

    // The nearest one counts. Somebody who asks for a well near a well means another one.
    private static void NearestOfAKind(string directory)
    {
        using var land = new Land(Path.Combine(directory, "kind.sim"), ["camp", "east", "west"], [("camp", "east", 3), ("east", "camp", 5), ("camp", "west", 3), ("west", "camp", 2)], new() { ["east"] = ["well"], ["west"] = ["well"] });
        land.Person(Ada, "camp"); land.To(1); RubricWay[] ways = [new() { Kind = "well", Points = -1 }]; string Ways() => string.Join(" ", land.Ask(Ada, ways).Places!.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => $"{p.Id} {p.Score} {p.Parts[0].Other}"));
        Require(Ways() == "camp -1000 ", $"She hasn't seen a well yet: {Ways()}"); land.Visit(Ada, "east"); Require(Ways() == "camp -3 east east -1000 ", $"One well: {Ways()}");
        land.Visit(Ada, "west"); Require(Ways() == "camp -3 east east -8 west west -5 east", $"Both: {Ways()}"); land.Change("untag", "east", "well"); land.Visit(Ada, "east"); Require(Ways() == "camp -3 west east -8 west west -1000 ", $"One is gone: {Ways()}");
    }

    // The short way to the well goes over a bridge. Once it's gone and she has seen that, only the long way is left. It isn't the nearest bridge any more either, but as long as she doesn't know, it is.
    private static void OverWhatIsGone(string directory)
    {
        using var land = new Land(Path.Combine(directory, "gone.sim"), ["camp", "hut", "bridge", "well"], [("camp", "hut", 1), ("hut", "camp", 1), ("hut", "bridge", 1), ("bridge", "hut", 1), ("bridge", "well", 1), ("well", "bridge", 1), ("camp", "well", 9), ("well", "camp", 9)], new() { ["bridge"] = ["crossing"], ["well"] = ["well"] });
        land.Person(Ada, "camp"); land.Visit(Ada, "hut", "bridge", "well"); RubricWay[] ways = [new() { Kind = "well", Points = -1 }, new() { Kind = "crossing", Points = -10 }];
        string Ways() => string.Join(" ", land.Ask(Ada, ways, "camp", "hut").Places!.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => $"{p.Id} {p.Score} {string.Join(",", p.Parts.Select(x => x.Other))}"));
        string before = Ways(); Require(before == "camp -23 bridge,well hut -12 bridge,well", $"Over the bridge: {before}"); land.Change("retire", "bridge"); Require(Ways() == before, $"She doesn't know yet: {Ways()}");
        land.Visit(Ada, "hut"); Require(Ways() == "camp -10009 ,well hut -10010 ,well", $"The bridge is gone: {Ways()}");
        // Nobody can go to the bridge itself any more, and a lot beside it is no way across. The way that the game gives to it counts all the same.
        string To(string site, params PlaceOption[] lots) => string.Join(" ", (lots.Length == 0 ? land.Ask(Ada, [new() { SiteId = site, Points = -1 }], "hut") : land.Lots(Ada, [new() { SiteId = site, Points = -1 }], lots)).Places!.Select(p => $"{p.Id} {p.Score}"));
        PlaceOption lot = new("lot") { Ways = [new("bridge", 1)] }; Require(To("bridge") == "hut -1000" && To("well", lot) == "lot -1000" && To("bridge", lot) == "lot -1", $"To the bridge {To("bridge")}, from beside it to the well {To("well", lot)}, and to it {To("bridge", lot)}");
    }

    // Ada wants to live near Ben. He moves while she's away.
    private static void WhereFriendsLive(string directory)
    {
        using var land = new Land(Path.Combine(directory, "friends.sim"), ["camp", "old", "new", "lot"], [("camp", "old", 2), ("old", "camp", 2), ("camp", "new", 7), ("new", "camp", 7), ("camp", "lot", 6), ("lot", "camp", 6), ("lot", "new", 1), ("new", "lot", 1)]); var game = land.Game;
        land.Person(Ada, "camp"); land.Person(Ben, "old"); land.Person("cid", "lot"); game.RecordSocial(new("likes", 0, Ada, "bond", Ben) { Affinity = 40 }); game.RecordSocial(new("hates", 0, Ada, "bond", "cid") { Affinity = -40 }); game.SetCharacter(new(Ben, 1)); game.ReportHome(new(Ben, 1, 0, "old"));
        RubricWay[] ways = [new() { Peers = true, Points = -1 }]; land.To(1); land.Visit(Ada, "lot"); PlaceChoice Picks() => land.Ask(Ada, ways, "camp", "lot");
        Require(Picks() is { Choice: "camp", Score: -2, Reasons: [{ Kind: "wayPeers", Id: "own", Other: "old" }] }, $"Ben lives at the old house: {Text(Picks())}"); game.ReportHome(new(Ben, 2, land.Now, "new")); Require(Picks().Choice == "camp", "She can't know that he has moved.");
        land.Visit(Ada, "new"); Require(Picks() is { Choice: "lot", Score: -1 }, $"She's been at the new one: {Text(Picks())}");
    }

    // A border that Ada may not cross is no way for her. Ben may cross it.
    private static void ThroughABorder(string directory)
    {
        using var land = new Land(Path.Combine(directory, "border.sim"), ["camp", "hall", "fort", "well"], [("camp", "hall", 1), ("hall", "camp", 1), ("hall", "fort", 1), ("fort", "hall", 1), ("fort", "well", 1), ("well", "fort", 1), ("camp", "well", 8), ("well", "camp", 8)]); var game = land.Game;
        land.Person(Ada, "camp"); land.Person(Ben, "camp", "crown"); land.To(1); foreach (string who in new[] { Ada, Ben }) land.Visit(who, "hall", "fort", "well"); RubricWay[] ways = [new() { SiteId = "well", Points = -1 }];
        Require(land.Ask(Ada, ways, "camp").Score == -3, "Through the hall and the fort."); game.DefineRegion(new("def", land.Now, "land", SiteIds: ["fort"])); game.SetRegionPolicy(new("shut", land.Now, "land", GateTransit: true, AllowNeutralAccess: false, AllowedAffiliations: ["crown"]));
        // Nobody stands at the border, so they only know it from before.
        Require(land.Ask(Ada, ways, "camp").Score == -8 && land.Ask(Ben, ways, "camp").Score == -3, $"Ada has to go around, and Ben doesn't: {land.Ask(Ada, ways, "camp").Score}, {land.Ask(Ben, ways, "camp").Score}.");
    }

    // The game can say how far it is from places that aren't on the map. From there on, people know the rest themselves.
    private static void Lots(string directory)
    {
        using var land = new Land(Path.Combine(directory, "lots.sim"), ["camp", "well"], [("camp", "well", 4), ("well", "camp", 6)]); land.Person(Ada, "camp"); land.To(1);
        RubricWay[] well = [new() { SiteId = "well", Points = -1 }], inn = [new() { Kind = "inn", Points = -1 }]; string Ways(PlaceChoice c) => string.Join(" ", c.Places!.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => $"{p.Id} {p.Score}"));
        PlaceOption[] lots = [new("a") { Ways = [new("camp", 2)] }, new("b") { Ways = [new("a", 3), new("well", 9)] }, new("c") { Kinds = ["inn"], Ways = [new("b", 1)] }, new("d")];
        Require(Ways(land.Lots(Ada, well, lots)) == "a -6 b -9 c -10 d -1000", $"To the well: {Ways(land.Lots(Ada, well, lots))}"); Require(Ways(land.Lots(Ada, inn, lots)) == "a -4 b -1 c -1000 d -1000", $"To the inn: {Ways(land.Lots(Ada, inn, lots))}");
        // It takes as long in both directions, whoever of the two says it. From the well to the camp it's 6, so that only counts from the well.
        land.Visit(Ada, "well"); Require(Ways(land.Lots(Ada, [new() { SiteId = "camp", Points = -1 }], new PlaceOption("a") { Ways = [new("b", 3)] }, new PlaceOption("b") { Ways = [new("well", 2)] })) == "a -11 b -8", "Over the well to the camp.");
        // Somebody who isn't on any map only knows what the game says.
        land.Game.BindActor(new("eve", "eve", "person")); Require(Ways(land.Lots("eve", well, lots)) == "a -12 b -9 c -10 d -1000", $"Eve: {Ways(land.Lots("eve", well, lots))}");
        foreach (var (why, wrong) in new (string, PlaceWay[])[] { ("another place", [new("a", 2)]), ("at least one tick", [new("b", 0)]), ("at least one tick", [new("b", -1)]), ("at least one tick", [new("b", 1_000_001)]), ("each way once", [new("b", 2), new("b", 3)]), ("", [new(" ", 2)]), ("", [null!]), ("Up to 64", [.. Enumerable.Range(0, 65).Select(i => new PlaceWay($"x{i}", 1))]) })
            Refuse(why, () => land.Lots(Ada, well, new PlaceOption("a") { Ways = wrong }));
        Require(land.Lots(Ada, well, new PlaceOption("a") { Ways = [.. Enumerable.Range(0, 64).Select(i => new PlaceWay($"x{i}", 1_000_000))] }).Score == -1_000, "64 long ones are fine.");
    }

    // The way can also be a limit. Exactly that far is still within it.
    private static void OnlyWithinLimits(string directory)
    {
        using var land = new Land(Path.Combine(directory, "limits.sim"), ["camp", "pit"], [("camp", "pit", 4), ("pit", "camp", 4)], new() { ["pit"] = ["smelly"] }); land.Person(Ada, "camp"); land.To(1); land.Visit(Ada, "pit");
        PlaceOption[] lots = [new("near") { Ways = [new("camp", 1)] }, new("far") { Ways = [new("camp", 5)] }, new("nowhere")]; string Allows(RubricWay way) => string.Join(" ", land.Lots(Ada, [way], lots).Places!.Select(p => p.Id).Order(StringComparer.Ordinal)); RubricWay camp = new() { SiteId = "camp" }, smell = new() { Kind = "smelly" };
        foreach (var (way, expected) in new[] { (camp with { Max = 1 }, "near"), (camp with { Max = 4 }, "near"), (camp with { Max = 5 }, "far near"), (camp with { Min = 1 }, "far near nowhere"), (camp with { Min = 2 }, "far nowhere"), (camp with { Min = 2, Max = 999 }, "far"), (camp with { Max = 1_000 }, "far near nowhere"), (smell with { Min = 6 }, "far nowhere"), (smell with { Min = 5, Max = 5 }, "near"), (camp with { Max = 0 }, "") })
            Require(Allows(way) == expected, $"{Text(way)}: {Allows(way)} instead of {expected}.");
        Require(land.Lots(Ada, [camp with { Max = 0 }], lots) is { Choice: null, Blocker: "limits" }, "Nothing left within the limits.");
    }

    // Somebody who likes to be alone minds a long way less.
    private static void WhoMindsTheWay(string directory)
    {
        using var land = new Land(Path.Combine(directory, "minds.sim"), ["camp"], []); land.Person(Ada, "camp"); land.To(1); PlaceOption[] lots = [new("near") { Ways = [new("camp", 10)] }]; RubricWay[] ways = [new() { SiteId = "camp", Points = -10, Leanings = new() { ["loner"] = -150, ["old"] = 100 } }];
        int revision = 0; foreach (var (loner, old, score) in new[] { (0, 0, -100), (100, 0, 50), (50, 0, -25), (0, 100, -200), (100, 100, -50) }) { land.Game.SetCharacter(new(Ada, ++revision) { Leanings = new() { ["loner"] = loner, ["old"] = old } }); Require(land.Lots(Ada, ways, lots).Score == score, $"Loner {loner}, old {old}: {land.Lots(Ada, ways, lots).Score} instead of {score}."); }
    }

    private static void Refused(string directory)
    {
        using var land = new Land(Path.Combine(directory, "refused.sim"), ["camp"], []); var game = land.Game; string before = land.Save(); RubricWay fine = new() { SiteId = "camp", Points = 1 };
        void Bad(string why, params RubricWay[] ways) => Refuse(why, () => game.DefineRubric(new("bad", 1) { Ways = ways }));
        Bad("only one of them", new RubricWay { Points = 1 }); Bad("only one of them", fine with { Kind = "well" }); Bad("only one of them", fine with { Peers = true }); Bad("only one of them", new RubricWay { Peers = false, Points = 1 }); Bad("only one of them", new RubricWay { Kind = "well", Peers = true, Points = 1 });
        Bad("needs points, a min or a max", fine with { Points = null }); Bad("go from 0", fine with { Min = -1 }); Bad("go from 0", fine with { Max = -1 }); Bad("go from 0", fine with { Min = 1_001 }); Bad("go from 0", fine with { Max = 1_001 }); Bad("min can't be above", fine with { Min = 5, Max = 4 });
        Bad("Points go up", fine with { Points = 1_000_001 }); Bad("Points go up", fine with { Points = -1_000_001 }); Bad("leanings need points", fine with { Points = null, Max = 5, Leanings = new() { ["calm"] = 5 } }); Bad("", fine with { SiteId = " " }); Bad("", new RubricWay { Kind = " ", Points = 1 }); Bad("", [null!]); Bad("", fine with { Leanings = new() { ["calm"] = 1_001 } });
        Bad("each of them once", fine, fine with { Points = 2 }); Bad("each of them once", new() { Peers = true, Points = 1 }, new() { Peers = true, Points = 2 }); Bad("up to 32", [.. Enumerable.Range(0, 33).Select(i => fine with { SiteId = $"s{i}" })]); Require(land.Save() == before, "A refused call changed something.");
        Require(game.DefineRubric(new("ok", 1) { Ways = [fine with { Points = 1_000_000, Min = 0, Max = 1_000 }, new() { Kind = "camp", Max = 5 }, .. Enumerable.Range(0, 30).Select(i => fine with { SiteId = $"s{i}" })] }), "32 are fine.");
        // The order doesn't matter, the same one again is fine, and no ways is the same as none named.
        Require(game.DefineRubric(new("two", 1) { Ways = [fine, new() { Kind = "well", Points = 1 }] }) && !game.DefineRubric(new("two", 1) { Ways = [new() { Kind = "well", Points = 1, Peers = false }, fine] }), "The same rubric again."); Refuse("Conflicting", () => game.DefineRubric(new("two", 1) { Ways = [fine] }));
        Require(game.DefineRubric(new("none", 1) { Distance = 1, Ways = [] }) && !game.DefineRubric(new("none", 1) { Distance = 1 }), "No ways.");
    }

    private static void Saves(string directory)
    {
        using var land = new Land(Path.Combine(directory, "saves.sim"), ["camp", "well"], [("camp", "well", 4), ("well", "camp", 6)]); land.Person(Ada, "camp"); land.To(1); land.Game.DefineRubric(new("plain", 1) { Distance = -1 }); Require(!land.Save().Contains("\"ways\"", StringComparison.Ordinal), "Without ways, nothing is written about them.");
        land.Game.DefineRubric(new("far", 1) { Ways = [new() { SiteId = "well", Points = -10, Leanings = new() { ["old"] = 50 } }, new() { Kind = "inn", Max = 9 }, new() { Peers = true, Min = 2 }] }); string once = land.Save(); land.Again(); Require(land.Save() == once, "Opening and saving it changed the save.");
        foreach (var edit in new Action<JsonArray>[] { w => w.Clear(), w => w[2]!["points"] = 1_000_001, w => w[2]!["points"] = null, w => w[2]!["kind"] = "inn", w => w[1]!["max"] = 1_001, w => w[1]!["min"] = 10, w => w[0]!["peers"] = false, w => w[1]!["kind"] = " ", w => w.Add(w[2]!.DeepClone()), w => { var first = w[0]!.DeepClone(); w.RemoveAt(0); w.Add(first); } })
            land.Edited(x => { var ways = x["behavior"]!["placeChoice"]!["rubrics"]!.AsArray().Single(r => (string?)r!["rubricId"] == "far")!["ways"]!.AsArray(); Require(ways.Count == 3 && (string?)ways[2]!["siteId"] == "well", "Setup: the order in the save."); edit(ways); });
    }
}
