#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#741: how places relate. What can be seen from where, what is heard where, and who knows it.</summary>
internal static class PlaceRelationsContract
{
    private const string Ada = "ada", Ben = "ben";

    internal static void Check(string directory)
    {
        foreach (var scene in new[] { WhoKnows, TheLaterVisit, NoiseOfTheForge, WhatCounts, WhereFriendsLive, OnlyWithinLimits, Named, Given, Gone, HowMany, Refused, BehindTheBorder, ABorderCloses, AroundTheBorder, MoreThanFits, TwiceInOneTick, WhatSpeaksForIt, AnyWay, Saves, NothingNew }) scene(directory);
        Console.WriteLine("PASS: #741 how places relate");
    }

    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static string Text(object? value) => JsonSerializer.Serialize(value);
    private static void Refuse(string expected, Action act)
    {
        string? answer = null;
        try { act(); } catch (ArgumentException ex) { answer = ex.Message; }
        Require(answer?.Contains(expected, StringComparison.Ordinal) == true, $"Expected '{expected}', got '{answer ?? "accepted"}'.");
    }

    /// <summary>Places on a line of roads. People go where they've promised to be.</summary>
    private sealed class Land : IDisposable
    {
        internal EngineSession Game;
        internal int Map;
        private readonly HostManifest manifest; private readonly string slot; private long batch; private int promises;
        internal long Now => Game.ReadAutonomy(new()).Tick;

        internal Land(string slot, string[] places, SiteRelation[]? first = null, string? encoding = null, int? retain = null)
        {
            this.slot = slot; string[] sorted = [.. places.Order(StringComparer.Ordinal)];
            manifest = new(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"])
                { CheckpointEncoding = encoding, Compaction = retain == null ? null : new CompactionPolicy(8, 8, 8) { RetainHabitatChanges = retain } };
            Game = EngineSession.Connect(manifest, slot);
            Game.DefineNeed(new("fun", 100, 0)); Game.DefineResource(new("toy", 1_000_000)); Game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)]));
            foreach (string place in sorted) Game.SupplyTarget(new("toy-" + place, "toy", 90_000, 1));
            Game.SetupAutonomy(new([.. places.Select((p, i) => new Site(p, [.. new[] { i - 1, i + 1 }.Where(x => x >= 0 && x < places.Length).Select(x => places[x])], ["toy-" + p]) { Relations = i == 0 ? first : null })], Retention: 5_000));
        }

        internal void Person(string who, string home) { Game.BindActor(new(who, who, "person", Capabilities: ["witness"])); Game.AddNeed(new(who, "fun", 100)); Game.EnrollActor(new(who, home)); }
        internal void Change(string kind, string site, string? other = null) => Require(Game.ReviseHabitat(new(++Map, kind, site, other)), "Setup: a change.");
        internal void Relate(string from, string relation, string to, int value) => Require(Game.ReviseHabitat(new(++Map, "relate", from, to) { Relation = relation, Value = value }), "Setup: a relation.");
        internal string At(string who) => Game.ReadAutonomy(new(who)).Actor!.Place;
        internal void To(long until) { while (Now < until) { long t = Now + 1; while (!Game.AdvanceAutonomy(new(t, 512, ++batch)).CaughtUp) { } } }
        /// <summary>They go there and come home again.</summary>
        internal void Visit(string who, string place)
        {
            Require(Game.SetCommitment(new(who, $"go-{++promises}", "guild", 1, "play", Now, Now + 40, 50, "toy-" + place)), "Setup: a promise.");
            bool been = false; for (int i = 0; i < 40 && !been; i++) { To(Now + 1); been = At(who) == place; }
            Require(been, $"Setup: {who} never gets to {place}."); To(Now + 20);
        }
        internal string Knows(string who, params string[] sites) => string.Join(", ", Game.KnownRelations(new(who, sites)).Relations.Select(r => $"{r.From} {r.Relation} {r.To} {r.Value}"));
        internal PlaceChoice Ask(string who, string rubric, params string[] sites) => Game.ChoosePlace(new(who, rubric) { SiteIds = sites.Length == 0 ? null : sites, Explain = true });
        internal void Edited(string reason, Action<JsonObject> edit) { Game.Save(); Game.Dispose(); SaveEdits.Refuse(manifest, slot, reason, edit); Game = EngineSession.Connect(manifest, slot); }
        internal void Again() { Game.Save(); Game.Dispose(); Game = EngineSession.Connect(manifest, slot); }
        internal string Save() { Game.Save(); return SaveEdits.Read(slot)["behavior"]!.ToJsonString(); }
        public void Dispose() => Game.Dispose();
    }

    // From the hill one sees the road. Ada has been up there, Ben hasn't. If a wall is built while she's away, she doesn't know it before she's back at one of the two.
    private static void WhoKnows(string directory)
    {
        foreach (string back in new[] { "hill", "road" })
        {
            using var land = new Land(Path.Combine(directory, $"knows-{back}.sim"), ["camp", "hill", "wood", "road"]);
            land.Person(Ada, "camp"); land.Person(Ben, "camp"); land.Relate("hill", "sees", "road", 800); land.To(2);
            Require(land.Knows(Ada, "hill", "road") == "" && land.Knows(Ben, "hill", "road") == "", "Nobody has been there yet.");
            land.Visit(Ada, "hill");
            Require(land.Knows(Ada, "hill") == "hill sees road 800" && land.Knows(Ada, "road") == "hill sees road 800" && land.Knows(Ada, "camp") == "", $"Ada knows {land.Knows(Ada, "road")}.");
            Require(land.Knows(Ben, "hill", "road") == "", "Ben has never been up there.");
            land.Relate("hill", "sees", "road", 50);
            Require(land.At(Ada) == "camp" && land.Knows(Ada, "road") == "hill sees road 800", $"She isn't there, but knows {land.Knows(Ada, "road")}.");
            land.Visit(Ada, back);
            Require(land.Knows(Ada, "road") == "hill sees road 50", $"Back at the {back} she knows {land.Knows(Ada, "road")}.");
            land.Person("cid", "road"); Require(land.Knows("cid", "hill") == "hill sees road 50", "Whoever stands on the road knows that they can be seen.");
            land.Relate("hill", "sees", "road", 60); Require(land.Knows("cid", "hill") == "hill sees road 60", "Where they are they see it at once.");
        }
    }

    // Ada has been at both places. Of what she saw there, the later visit counts, also if there's nothing left by then.
    private static void TheLaterVisit(string directory)
    {
        foreach (bool hillFirst in new[] { true, false }) foreach (int after in new[] { 0, 300 })
        {
            using var land = new Land(Path.Combine(directory, $"later-{hillFirst}-{after}.sim"), ["hill", "camp", "road"]);
            string first = hillFirst ? "hill" : "road", then = hillFirst ? "road" : "hill";
            land.Person(Ada, "camp"); land.Relate("hill", "sees", "road", 800); land.Visit(Ada, first); land.Relate("hill", "sees", "road", after); land.Visit(Ada, then);
            Require(land.Knows(Ada, "hill") == (after == 0 ? "" : "hill sees road 300"), $"First {first}, then {then}, {after}: {land.Knows(Ada, "hill")}.");
            land.Relate("hill", "sees", "road", 700); land.Visit(Ada, first);
            Require(land.Knows(Ada, "road") == "hill sees road 700", $"After {first} again: {land.Knows(Ada, "road")}.");
        }
    }

    // The forge is loud. Ada wants to sleep where it's quiet, and says why.
    private static void NoiseOfTheForge(string directory)
    {
        using var land = new Land(Path.Combine(directory, "forge.sim"), ["lot-a", "camp", "lot-b", "forge"]);
        land.Person(Ada, "camp"); land.Change("tag", "forge", "workshop"); land.Relate("forge", "noise", "lot-b", 700); land.Relate("forge", "noise", "lot-a", 100);
        foreach (string place in new[] { "lot-a", "lot-b", "forge" }) land.Visit(Ada, place);
        string[] lots = ["lot-a", "lot-b"];
        var game = land.Game; game.DefineRubric(new("near", 1) { Distance = -1 });
        game.DefineRubric(new("sleep", 1) { Relations = [new("noise") { Incoming = true, Kind = "workshop", Points = -2 }] });
        Require(land.Ask(Ada, "near", lots).Places!.All(p => p.Parts.All(x => x.Kind == "distance")), "A rubric that doesn't ask about relations doesn't mention them.");
        var choice = land.Ask(Ada, "sleep", lots);
        Require(choice is { Choice: "lot-a", Score: -200 } && choice.Places!.Single(p => p.Id == "lot-b") is { Score: -1_400, Parts: [{ Kind: "relationFrom", Id: "noise", Other: "forge", Points: -1_400 }] }, $"Where's it quiet? {Text(choice)}");
        Require(choice.Reasons is [{ Kind: "relationFrom", Id: "noise", Points: 600, Other: "forge" }], $"Why? {Text(choice.Reasons)}");
        // Somebody who doesn't mind noise.
        game.DefineRubric(new("sleep", 2) { Relations = [new("noise") { Incoming = true, Kind = "workshop", Points = -2, Leanings = new() { ["calm"] = 100 } }] });
        game.SetCharacter(new(Ada, 1) { Leanings = new() { ["calm"] = -100 } });
        Require(land.Ask(Ada, "sleep", lots) is { Score: 0 } deaf && deaf.Reasons.Length == 0, "With calm at -100 the noise counts nothing.");
        // From here to there is something else than from there to here.
        game.DefineRubric(new("sleep", 3) { Relations = [new("noise") { Points = -2 }] });
        Require(land.Ask(Ada, "sleep", lots) is { Score: 0 }, "The lots make no noise themselves.");
        Require(land.Ask(Ada, "sleep", "forge") is { Score: -1_400 } loud && loud.Places![0].Parts is [{ Kind: "relationTo", Other: "lot-b" }], $"The forge does: {Text(land.Ask(Ada, "sleep", "forge"))}");
    }

    // Of several other places the one with the highest value counts, and only those that the rubric means.
    private static void WhatCounts(string directory)
    {
        using var land = new Land(Path.Combine(directory, "counts.sim"), ["lot", "camp", "inn", "forge", "mill", "house"]);
        land.Person(Ada, "camp"); land.Person(Ben, "house"); land.Person("cid", "mill"); var game = land.Game;
        land.Change("tag", "forge", "workshop"); land.Change("tag", "mill", "workshop"); land.Change("tag", "inn", "social");
        foreach (var (from, value) in new[] { ("forge", 300), ("mill", 400), ("inn", 900), ("house", 200), ("camp", 50) }) land.Relate(from, "noise", "lot", value);
        land.Relate("forge", "smoke", "lot", 1_000);
        RubricRelation Noise() => new("noise") { Incoming = true, Points = 1 };
        foreach (string place in new[] { "lot", "inn", "forge" }) land.Visit(Ada, place);
        int version = 0;
        long Counts(params RubricRelation[] asked) { game.DefineRubric(new("r", ++version) { Relations = asked }); return land.Ask(Ada, "r", "lot").Score!.Value; }
        void Is(long expected, string what, params RubricRelation[] asked) { long got = Counts(asked); Require(got == expected, $"{what}: {got} instead of {expected}."); }
        Is(900, "Any of them", Noise()); Is(300, "The forge", Noise() with { SiteId = "forge" }); Is(0, "A place without it", Noise() with { SiteId = "moon" }); Is(900, "The inn is a social place", Noise() with { Kind = "social" });
        // She has heard the mill, but doesn't know that it's a workshop before she's seen it.
        Is(300, "Workshops", Noise() with { Kind = "workshop" }); land.Visit(Ada, "mill"); Is(400, "Workshops, now with the mill", Noise() with { Kind = "workshop" });
        Is(0, "Nobody she likes yet", Noise() with { Peers = true });
        game.RecordSocial(new("likes", land.Now, Ada, "bond", Ben) { Affinity = 40 }); game.RecordSocial(new("hates", land.Now, Ada, "bond", "cid") { Affinity = -40 });
        Is(200, "Ben's house, not Cid's", Noise() with { Peers = true });
        // The same relation asked about twice is one reason, and the place that counts most stands for it.
        Is(900 - 3 * 300, "The inn counts for it, the forge against it", Noise(), Noise() with { SiteId = "forge", Points = -3 });
        Is(900 - 2 * 300, "Both", Noise(), Noise() with { SiteId = "forge", Points = -2 });
        Require(land.Ask(Ada, "r", "lot").Places![0].Parts is [{ Kind: "relationFrom", Id: "noise", Points: 300, Other: "inn" }], $"One reason: {Text(land.Ask(Ada, "r", "lot"))}");
        Is(900 + 1_000 * 2, "Two different ones", Noise(), new("smoke") { Incoming = true, Points = 2 });
        // Two as loud as each other: the answer names the one that comes first by name.
        land.Relate("camp", "noise", "lot", 900); land.Visit(Ada, "lot"); Is(900, "As loud", Noise()); Require(land.Ask(Ada, "r", "lot").Places![0].Parts[0].Other == "camp", "Of two that are as loud, the first by name.");
    }

    // Ada wants to live where Ben's house can be heard. When he moves while she's away, she goes on looking near the old one until she sees that it's empty.
    private static void WhereFriendsLive(string directory)
    {
        using var land = new Land(Path.Combine(directory, "friends.sim"), ["lot-a", "old", "camp", "new", "lot-b"]); var game = land.Game;
        land.Person(Ada, "camp"); land.Person(Ben, "old"); game.RecordSocial(new("likes", 0, Ada, "bond", Ben) { Affinity = 40 }); game.SetCharacter(new(Ben, 1)); game.ReportHome(new(Ben, 1, 0, "old"));
        game.DefineRubric(new("near", 1) { Relations = [new("hears") { Incoming = true, Peers = true, Points = 1 }] });
        land.Relate("old", "hears", "lot-a", 500); land.Relate("new", "hears", "lot-b", 500);
        foreach (string place in new[] { "lot-a", "lot-b" }) land.Visit(Ada, place);
        string Picks() => land.Ask(Ada, "near", "lot-a", "lot-b") is { Score: 500 } choice ? choice.Choice! : "none";
        Require(Picks() == "lot-a", $"Near Ben's old house: {Picks()}."); game.ReportHome(new(Ben, 2, land.Now, "new"));
        Require(Picks() == "lot-a", $"She can't know that he has moved, but picks {Picks()}."); land.Again(); Require(Picks() == "lot-a", "Opened again.");
        land.Visit(Ada, "new"); Require(Picks() == "lot-b", $"She's been at his new house: {Picks()}.");
    }

    private static void OnlyWithinLimits(string directory)
    {
        using var land = new Land(Path.Combine(directory, "limits.sim"), ["lot-a", "camp", "lot-b", "hill"]);
        land.Person(Ada, "camp"); land.Relate("hill", "sees", "lot-b", 400); land.Relate("hill", "sees", "camp", 1_000);
        foreach (string place in new[] { "lot-a", "lot-b" }) land.Visit(Ada, place);
        int version = 0;
        void Allows(string expected, RubricRelation asked)
        {
            land.Game.DefineRubric(new("r", ++version) { Relations = [asked with { Incoming = true }] });
            string got = string.Join(" ", land.Ask(Ada, "r", "lot-a", "lot-b", "camp").Places!.Select(p => p.Id));
            Require(got == expected, $"{Text(asked)}: {got} instead of {expected}.");
        }
        Allows("lot-a", new("sees") { Max = 0 }); Allows("lot-a", new("sees") { Max = 399 }); Allows("lot-a lot-b", new("sees") { Max = 400 });
        Allows("camp lot-b", new("sees") { Min = 1 }); Allows("camp", new("sees") { Min = 401 }); Allows("lot-b", new("sees") { Min = 400, Max = 400 }); Allows("camp lot-a lot-b", new("sees") { Min = 0 });
        Allows("camp lot-a lot-b", new("sees") { Max = 0, SiteId = "wood" }); Allows("", new("sees") { Min = 1, Kind = "tower" });
        Require(land.Ask(Ada, "r", "lot-a", "lot-b", "camp") is { Choice: null, Blocker: "limits", Known: 3 }, "Nothing left within the limits.");
    }

    // The game can name places that aren't on the map, such as where a house could stand.
    private static void Named(string directory)
    {
        using var land = new Land(Path.Combine(directory, "named.sim"), ["camp", "forge"]);
        land.Person(Ada, "camp"); land.Change("tag", "forge", "workshop"); land.To(1); var game = land.Game;
        game.DefineRubric(new("home", 1) { Relations = [new("noise") { Incoming = true, Kind = "workshop", Max = 500, Points = -1 }, new("view") { SiteId = "lake", Points = 1 }] });
        PlaceOption[] lots = [new("next-door") { Relations = [new("noise", "forge", 900) { Incoming = true }, new("view", "lake", 1_000)] }, new("lakeside") { Relations = [new("view", "lake", 300), new("noise", "forge", 100) { Incoming = true }] },
            new("behind") { Relations = [new("noise", "forge", 100) { Incoming = false }] }];
        string Pick() => Text(game.ChoosePlace(new(Ada, "home") { Options = lots, Explain = true }));
        Require(game.ChoosePlace(new(Ada, "home") { Options = lots }) is { Choice: "next-door", Allowed: 3 }, $"She doesn't know that the forge is a workshop: {Pick()}");
        land.Visit(Ada, "forge");
        Require(game.ChoosePlace(new(Ada, "home") { Options = lots }) is { Choice: "lakeside", Score: 200, Allowed: 2 }, $"Now she does: {Pick()}");
        // An option can stand for the other place too.
        game.DefineRubric(new("pair", 1) { Relations = [new("noise") { Incoming = true, Kind = "pub", Points = -1 }] });
        Require(game.ChoosePlace(new(Ada, "pair") { Options = [new("a") { Relations = [new("noise", "b", 5) { Incoming = true }] }, new("b") { Kinds = ["pub"] }], Explain = true }).Places!.Single(p => p.Id == "a").Score == -5, "The other one is an option.");
        foreach (var (wrong, why) in new (SiteRelation[], string)[] { ([new("noise", "a", 5)], "another place"), ([new("noise", "b", 0)], "from 1 to"), ([new("noise", "b", 1_001)], "from 1 to"), ([new("noise", "b", 5), new("noise", "b", 6)], "once"), ([null!], ""),
            ([.. Enumerable.Range(0, 129).Select(i => new SiteRelation("noise", $"x{i}", 5))], "Up to 128") })
            Refuse(why, () => game.ChoosePlace(new(Ada, "pair") { Options = [new("a") { Relations = wrong }] }));
    }

    // Relations can be there from the start. The game names each of them once.
    private static void Given(string directory)
    {
        string slot = Path.Combine(directory, "given.sim"), later = Path.Combine(directory, "given-later.sim");
        using var land = new Land(slot, ["hill", "camp", "road"], [new("sees", "road", 800), new("hears", "camp", 20)]); using var same = new Land(later, ["hill", "camp", "road"]);
        same.Relate("hill", "hears", "camp", 20); same.Relate("hill", "sees", "road", 800);
        foreach (var one in new[] { land, same }) { one.Person(Ada, "camp"); one.To(1); Require(one.Knows(Ada, "hill") == "hill hears camp 20", $"In the camp: {one.Knows(Ada, "hill")}."); one.Visit(Ada, "hill"); one.Again(); }
        Require(land.Knows(Ada, "hill") == "hill hears camp 20, hill sees road 800" && Text(land.Game.KnownRelations(new(Ada, ["hill"]))) == Text(same.Game.KnownRelations(new(Ada, ["hill"]))), "From the start or later, it's the same.");
        Site[] Sites(params SiteRelation[] first) => [new("camp", ["hill"], []), new("hill", ["camp"], []) { Relations = first }];
        void No(string why, params SiteRelation[] first)
        {
            using var game = EngineSession.Connect(new(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), Path.Combine(directory, "given-no.sim"));
            Refuse(why, () => game.SetupAutonomy(new(Sites(first)))); game.SetupAutonomy(new(Sites()));
        }
        No("unknown or retired", new SiteRelation("sees", "moon", 5)); No("another place", new SiteRelation("sees", "hill", 5)); No("from 1 to", new SiteRelation("sees", "camp", 0)); No("from 1 to", new SiteRelation("sees", "camp", 1_001));
        No("each only once", new("sees", "camp", 5), new("sees", "camp", 6)); No("Name each relation once", new SiteRelation("sees", "camp", 5) { Incoming = true }); No("no tick", new SiteRelation("sees", "camp", 5) { Tick = 0 }); No("", new SiteRelation(" ", "camp", 5));
        // The same setup again is fine, and another one isn't.
        using var twice = EngineSession.Connect(new(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]), Path.Combine(directory, "given-twice.sim"));
        Require(twice.SetupAutonomy(new(Sites(new("sees", "camp", 5), new("hears", "camp", 5)))) && !twice.SetupAutonomy(new(Sites(new("hears", "camp", 5), new("sees", "camp", 5) { Incoming = false }))), "The same places again.");
        Refuse("different habitat", () => twice.SetupAutonomy(new(Sites(new SiteRelation("sees", "camp", 5)))));
    }

    // Nothing relates to a place that is gone. Whoever hasn't been back still remembers it.
    private static void Gone(string directory)
    {
        using var land = new Land(Path.Combine(directory, "gone.sim"), ["tower", "camp", "road"]);
        land.Person(Ada, "camp"); land.Relate("tower", "sees", "road", 900); land.Relate("road", "leads", "tower", 5); land.Relate("road", "leads", "camp", 7); land.Visit(Ada, "road"); land.Relate("tower", "sees", "camp", 400);
        land.Change("retire", "tower");
        Require(land.Knows(Ada, "tower") == "road leads tower 5, tower sees road 900", $"She remembers {land.Knows(Ada, "tower")}.");
        land.Visit(Ada, "road"); Require(land.Knows(Ada, "tower", "road") == "road leads camp 7", $"Now she knows {land.Knows(Ada, "tower", "road")}.");
        Refuse("retired", () => land.Game.ReviseHabitat(new(land.Map + 1, "relate", "tower", "road") { Relation = "sees", Value = 5 })); Refuse("Missing endpoint", () => land.Game.ReviseHabitat(new(land.Map + 1, "relate", "road", "tower") { Relation = "sees", Value = 5 }));
        land.Again(); Require(land.Knows(Ada, "tower", "road") == "road leads camp 7", "Opened again.");
    }

    private static void HowMany(string directory)
    {
        using var land = new Land(Path.Combine(directory, "many.sim"), ["camp", "hill", "road"]);
        for (int i = 0; i < 64; i++) { land.Relate("hill", $"r{i}", "road", 1 + i); land.Relate("road", $"r{i}", "hill", 1 + i); }
        LimitUse Use() => land.Game.ReadLimits().Limits.Single(l => l.Limit == "siteRelations");
        Require(Use() is { Used: 128, Allowed: 128, Owner: "site", OwnerId: "hill" }, $"Both ends count: {Use()}");
        foreach (var (from, to) in new[] { ("hill", "camp"), ("camp", "hill") })
            Refuse("'siteRelations' of site 'hill'", () => land.Game.ReviseHabitat(new(land.Map + 1, "relate", from, to) { Relation = "more", Value = 5 }));
        land.Relate("hill", "more", "camp", 0); land.Relate("camp", "more", "hill", 0); Require(Use().Used == 128, "Taking away what isn't there needs no room.");
        land.Relate("hill", "r0", "road", 9); land.Relate("hill", "r0", "road", 0); land.Relate("hill", "r0", "road", 0); land.Relate("camp", "more", "hill", 5);
        Require(Use().Used == 128, $"One less, one more: {Use()}"); land.Again(); Require(Use().Used == 128, "Opened again.");
    }

    private static void Refused(string directory)
    {
        using var land = new Land(Path.Combine(directory, "refused.sim"), ["camp", "hill"]); land.Person(Ada, "camp"); land.To(1); var game = land.Game; string before = land.Save();
        void No(string why, HabitatChange change) => Refuse(why, () => game.ReviseHabitat(change));
        HabitatChange ok = new(1, "relate", "hill", "camp") { Relation = "sees", Value = 5 };
        No("Invalid habitat revision", ok with { Relation = null }); No("Invalid habitat revision", ok with { Value = null }); No("Invalid habitat revision", ok with { Kind = "measure" }); No("Invalid habitat revision", ok with { Cost = 2 }); No("Invalid habitat revision", ok with { Revision = 2 });
        No("from 0 to 1000", ok with { Value = -1 }); No("from 0 to 1000", ok with { Value = 1_001 }); No("Missing endpoint", ok with { Other = "hill" }); No("Missing endpoint", ok with { Other = "moon" }); No("nonblank ID", ok with { Relation = " " }); No("nonblank ID", ok with { Other = null });
        void Bad(string why, params RubricRelation[] relations) => Refuse(why, () => game.DefineRubric(new("bad", 1) { Relations = relations }));
        RubricRelation fine = new("sees") { Points = 1 };
        Bad("needs points", new RubricRelation("sees")); Bad("not several", fine with { SiteId = "hill", Kind = "tower" }); Bad("not several", fine with { SiteId = "hill", Peers = true }); Bad("go from 0", fine with { Min = -1 }); Bad("go from 0", fine with { Max = 1_001 }); Bad("go from 0", fine with { Min = 1_001 });
        Bad("go from 0", fine with { Max = -1 }); Bad("min can't be above", fine with { Min = 5, Max = 4 }); Bad("Points go up", fine with { Points = 1_000_001 }); Bad("leanings need points", new RubricRelation("sees") { Min = 1, Leanings = new() { ["calm"] = 5 } }); Bad("each of them once", fine, fine with { Points = 2 });
        Bad("each of them once", fine, fine with { Incoming = false, Peers = false }); Bad("up to 32", [.. Enumerable.Range(0, 33).Select(i => fine with { SiteId = $"s{i}" })]); Bad("", fine with { Kind = " " }); Bad("", fine with { SiteId = " " }); Bad("", new RubricRelation(" ") { Points = 1 });
        Refuse("1 to 64", () => game.KnownRelations(new(Ada, []))); Refuse("1 to 64", () => game.KnownRelations(new(Ada, [.. Enumerable.Range(0, 65).Select(i => $"s{i}")]))); Refuse("", () => game.KnownRelations(new(Ada, [" "])));
        Require(land.Save() == before, "A refused call changed something.");
        // The order of what a rubric asks doesn't matter, and the same one again is fine.
        Require(game.DefineRubric(new("two", 1) { Relations = [fine, fine with { Incoming = true }] }) && !game.DefineRubric(new("two", 1) { Relations = [fine with { Incoming = true }, fine with { Incoming = false }] }), "The same rubric again.");
        Refuse("Conflicting", () => game.DefineRubric(new("two", 1) { Relations = [fine] }));
    }

    // Somebody who can't get past a border doesn't learn that there's something behind it.
    private static void BehindTheBorder(string directory)
    {
        using var game = EngineSession.Connect(new(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "regions"]), Path.Combine(directory, "border.sim"));
        game.DefineNeed(new("fun", 100, 0)); game.SetupAutonomy(new([new("camp", ["fort", "hill"], []), new("fort", ["camp"], []), new("hill", ["camp"], [])]));
        int map = 0; void Relate(string from, string to) => game.ReviseHabitat(new(++map, "relate", from, to) { Relation = "sees", Value = 500 });
        Relate("camp", "fort"); Relate("fort", "camp"); Relate("hill", "camp");
        foreach (var (who, side) in new[] { (Ada, "crown"), (Ben, "rebels") }) { game.BindActor(new(who, who, "person", Affiliations: [side])); game.AddNeed(new(who, "fun", 100)); game.EnrollActor(new(who, "camp")); }
        string Knows(string who) => string.Join(", ", game.KnownRelations(new(who, ["camp"])).Relations.Select(r => $"{r.From} {r.To}"));
        Require(Knows(Ada) == "camp fort, fort camp, hill camp" && Knows(Ben) == Knows(Ada), $"Without a border: {Knows(Ben)}.");
        game.DefineRegion(new("def", 0, "keep", GateTransit: true, AllowNeutralAccess: false, AllowedAffiliations: ["crown"], SiteIds: ["fort"]));
        Require(Knows(Ada) == "camp fort, fort camp, hill camp" && Knows(Ben) == "hill camp", $"Ada knows {Knows(Ada)}, and Ben, who may not go there, {Knows(Ben)}.");
    }

    // Ada has heard the forge from the lot. Then a border closes between the two. She doesn't see what changes behind it any more, but she still knows what she knew, and she forgets it when she'd have forgotten it anyway.
    private static void ABorderCloses(string directory)
    {
        foreach (bool road in new[] { false, true }) foreach (bool here in new[] { false, true }) foreach (bool opens in new[] { false, true })
        {
            string slot = Path.Combine(directory, $"closes-{road}-{here}-{opens}.sim"), at = $"Road {road}, at the lot {here}, opens again {opens}";
            var manifest = new HostManifest(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "regions"]); var game = EngineSession.Connect(manifest, slot);
            game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("toy", 1_000_000)); game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)])); string[] places = ["camp", "forge", "lot"];
            foreach (string place in places) game.SupplyTarget(new("toy-" + place, "toy", 90_000, 1));
            game.SetupAutonomy(new([new("camp", ["lot"], ["toy-camp"]), new("forge", ["lot"], ["toy-forge"]), new("lot", ["camp", "forge"], ["toy-lot"])], Retention: 60));
            game.ReviseHabitat(new(1, "relate", "forge", "lot") { Relation = "noise", Value = 700 }); game.ReviseHabitat(new(2, "relate", "lot", "camp") { Relation = "sees", Value = 90 }); int map = 2;
            game.BindActor(new(Ada, Ada, "person", Affiliations: ["rebels"])); game.AddNeed(new(Ada, "fun", 100)); game.EnrollActor(new(Ada, "camp")); game.DefineRubric(new("sleep", 1) { Relations = [new("noise") { Incoming = true, Max = 600 }] });
            game.DefineRegion(new("def-1", 0, "keep", SiteIds: ["forge"])); if (road) { game.DefineRegion(new("def-2", 0, "out", SiteIds: ["camp", "lot"])); game.DefineRegionEdge(new("def-3", 0, "road", "out", "keep", Bidirectional: true)); }
            long now = 0, batch = 0; int promises = 0; void To(long until) { while (now < until) { now++; while (!game.AdvanceAutonomy(new(now, 512, ++batch)).CaughtUp) { } } }
            void Go(string place) { game.SetCommitment(new(Ada, $"go-{++promises}", "guild", 1, "play", now, now + 30, 50, "toy-" + place)); for (int i = 0; i < 30 && game.ReadAutonomy(new(Ada)).Actor!.Place != place; i++) To(now + 1); }
            string Knows() => string.Join(", ", game.KnownRelations(new(Ada, ["forge"])).Relations.Select(r => $"{r.From} {r.To} {r.Value} at {r.Tick}"));
            bool Quiet() => game.ChoosePlace(new(Ada, "sleep") { SiteIds = ["lot"] }).Choice == "lot";
            Go("forge"); Go("lot"); if (!here) Go("camp"); string before = Knows(); long last = game.KnownRelations(new(Ada, ["forge"])).Relations.Single().Tick;
            Require(before == $"forge lot 700 at {last}" && !Quiet() && (here ? last == now : last < now), $"{at}, before: {before}.");
            if (road) game.UpdateRegionEdge(new("close", now, "road", Open: false)); else game.SetRegionPolicy(new("close", now, "keep", GateTransit: true, AllowNeutralAccess: false, AllowedAffiliations: ["crown"]));
            game.ReviseHabitat(new(++map, "relate", "forge", "lot") { Relation = "noise", Value = 100 });
            void Same(string when) => Require(Knows() == $"forge lot 700 at {last}" && !Quiet(), $"{at}, {when}: {Knows()}, instead of {before}.");
            Same("closed"); To(now + 5); Same("five ticks later"); Go("lot"); Same("at the lot again"); game.Save(); string text = SaveEdits.Read(slot)["behavior"]!.ToJsonString(); game.Dispose(); game = EngineSession.Connect(manifest, slot); Same("opened again"); game.Save();
            Require(SaveEdits.Read(slot)["behavior"]!.ToJsonString() == text, $"{at}: opening and saving it changed the save."); game.Dispose();
            foreach (var edit in new Action<JsonObject>[] { r => r["tick"] = -1, r => r["tick"] = now + 1, r => r["value"] = 0 })
                SaveEdits.Refuse(manifest, slot, "Invalid behavior checkpoint.", x => edit(x["behavior"]!["autonomy"]!["minds"]![0]!["sightings"]!.AsArray().Single(s => (string?)s!["siteId"] == "lot")!["relations"]!.AsArray().Single(r => (string?)r!["other"] == "forge")!.AsObject()));
            game = EngineSession.Connect(manifest, slot);
            if (opens)
            {
                if (road) game.UpdateRegionEdge(new("open", now, "road", Open: true)); else game.SetRegionPolicy(new("open", now, "keep", GateTransit: false));
                Require(Knows() == $"forge lot 100 at {now}" && Quiet(), $"{at}, open: {Knows()}.");
            }
            else { To(last + 59); Same("just before she forgets"); To(last + 60); Require(Knows() == "" && Quiet(), $"{at}, too long ago: {Knows()}."); }
            game.Dispose();
        }
    }

    // The road between forge and lot is closed, but there's a way round through the camp. Ada is at both places after each other and sees from neither what's at the other. She still knows what she knew before.
    private static void AroundTheBorder(string directory)
    {
        foreach (string first in new[] { "forge", "lot" })
        {
            string slot = Path.Combine(directory, $"around-{first}.sim"), other = first == "lot" ? "forge" : "lot"; var manifest = new HostManifest(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "regions"]);
            using var game = EngineSession.Connect(manifest, slot);
            game.DefineNeed(new("fun", 100, 0)); game.DefineResource(new("toy", 1_000_000)); game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 1)])); foreach (string place in new[] { "camp", "forge", "lot" }) game.SupplyTarget(new("toy-" + place, "toy", 90_000, 1));
            game.SetupAutonomy(new([new("camp", ["forge", "lot"], ["toy-camp"]), new("forge", ["camp", "lot"], ["toy-forge"]), new("lot", ["camp", "forge"], ["toy-lot"])], Retention: 60)); game.ReviseHabitat(new(1, "relate", "forge", "lot") { Relation = "noise", Value = 700 });
            game.BindActor(new(Ada, Ada, "person")); game.AddNeed(new(Ada, "fun", 100)); game.EnrollActor(new(Ada, "camp")); game.DefineRegion(new("def-1", 0, "keep", SiteIds: ["forge"])); game.DefineRegion(new("def-2", 0, "out", SiteIds: ["lot"])); game.DefineRegionEdge(new("def-3", 0, "road", "out", "keep", Bidirectional: true));
            long now = 0, batch = 0; int promises = 0; string Knows() => string.Join(", ", game.KnownRelations(new(Ada, ["forge"])).Relations.Select(r => $"{r.From} {r.To} {r.Value} at {r.Tick}"));
            void Go(string place) { game.SetCommitment(new(Ada, $"go-{++promises}", "guild", 1, "play", now, now + 30, 50, "toy-" + place)); for (int i = 0; i < 30 && game.ReadAutonomy(new(Ada)).Actor!.Place != place; i++) { now++; while (!game.AdvanceAutonomy(new(now, 512, ++batch)).CaughtUp) { } } Require(game.ReadAutonomy(new(Ada)).Actor!.Place == place, $"Setup: at {place}."); }
            Go(first); string known = $"forge lot 700 at {now}"; Require(Knows() == known, $"First at {first}: {Knows()}."); game.UpdateRegionEdge(new("close", now, "road", Open: false)); game.ReviseHabitat(new(2, "relate", "forge", "lot") { Relation = "noise", Value = 100 });
            foreach (string next in new[] { other, first, other }) { Go(next); Require(Knows() == known, $"First at {first}, now at {next}: '{Knows()}' instead of {known}."); }
        }
    }

    // What they still know from before a border closed takes what's left of the 128. A save with more couldn't be opened.
    private static void MoreThanFits(string directory)
    {
        string slot = Path.Combine(directory, "fits.sim"); var manifest = new HostManifest(1, "land", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "regions"]); var game = EngineSession.Connect(manifest, slot);
        game.DefineNeed(new("fun", 100, 0)); game.SetupAutonomy(new([new("camp", ["lot"], []), new("forge", ["lot"], []), new("lot", ["camp", "forge"], [])])); int map = 0; void Relate(string from, int i, int value) => game.ReviseHabitat(new(++map, "relate", from, "lot") { Relation = $"r{i:000}", Value = value });
        for (int i = 0; i < 100; i++) Relate("forge", i, 500);
        game.BindActor(new(Ada, Ada, "person")); game.AddNeed(new(Ada, "fun", 100)); game.EnrollActor(new(Ada, "lot")); game.AdvanceAutonomy(new(1, 512, 1)); (int Forge, int Camp) Knows() { var all = game.KnownRelations(new(Ada, ["lot"])).Relations; return (all.Count(r => r.From == "forge"), all.Count(r => r.From == "camp")); }
        Require(Knows() == (100, 0), $"Before: {Knows()}."); game.DefineRegion(new("def", 1, "keep", GateTransit: true, AllowNeutralAccess: false, AllowedAffiliations: ["crown"], SiteIds: ["forge"]));
        for (int i = 0; i < 100; i++) { Relate("forge", i, 0); Relate("camp", i, 300); }
        Require(Knows() == (28, 100), $"Afterwards: {Knows()}."); game.AdvanceAutonomy(new(2, 512, 2)); game.Save(); game.Dispose(); game = EngineSession.Connect(manifest, slot); Require(Knows() == (28, 100), $"Opened again: {Knows()}."); game.Dispose();
    }

    // A game can report that somebody stopped in the same tick in which they left. Then the place where they are now counts, because they've been there last.
    private static void TwiceInOneTick(string directory)
    {
        foreach (int after in new[] { 900, 0 }) foreach (var (from, to) in new[] { ("north", "south"), ("south", "north") })
        {
            string slot = Path.Combine(directory, $"twice-{after}-{from}.sim"); var manifest = new HostManifest(1, "roads", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
            var game = EngineSession.Connect(manifest, slot);
            game.DefineNeed(new("food", 100, 0)); game.DefineResource(new("meal", 1_000)); game.DefineAction(new("eat", 1, "meal", 1, 1, [new("food", 50)])); game.SupplyTarget(new("table", "meal", 900, 1));
            game.SetupAutonomy(new([new("inn", ["north", "south"], ["table"]), new("north", ["inn", "south"], []), new("south", ["inn", "north"], [])], Execution: "host"));
            game.ReviseHabitat(new(1, "relate", "north", "south") { Relation = "sees", Value = 300 }); game.BindActor(new(Ada, Ada, "person")); game.AddNeed(new(Ada, "food", 10)); game.EnrollActor(new(Ada, from));
            game.AdvanceAutonomy(new(0, 512, 1)); var step = game.ReadAutonomy(new(Ada)).Actor!.Step!;
            game.ReviseHabitat(new(2, "relate", "north", "south") { Relation = "sees", Value = after });
            Require(game.StopJourney(new("roads", "stop", Ada, 0, step.Token, from, "inn", to, 0, 2, "blocked")), "Setup: she stops.");
            string Knows() => string.Join(", ", game.KnownRelations(new(Ada, ["north"])).Relations.Select(r => $"{r.Value} at {r.Tick}")); string now = after == 0 ? "" : "900 at 0";
            Require(game.ReadAutonomy(new(Ada)).Actor!.Place == to && Knows() == now, $"From {from} to {to} in one tick, now {after}: she knows '{Knows()}'.");
            game.Save(); game.Dispose(); game = EngineSession.Connect(manifest, slot); Require(Knows() == now, $"Opened again: '{Knows()}'."); game.Dispose();
        }
    }

    // One reason stands for all the places with the same relation. It names one that counts the same way as all of them together.
    private static void WhatSpeaksForIt(string directory)
    {
        foreach (int sign in new[] { 1, -1 })
        {
            using var land = new Land(Path.Combine(directory, $"speaks-{sign}.sim"), ["camp", "forge", "house", "inn"]); land.Person(Ada, "camp");
            land.Game.DefineRubric(new("near", 1) { Relations = [new("sees") { SiteId = "inn", Points = sign }, new("sees") { SiteId = "house", Points = sign }, new("sees") { SiteId = "forge", Points = -2 * sign }] });
            var choice = land.Game.ChoosePlace(new(Ada, "near") { Explain = true, Options = [new("lot") { Relations = [new("sees", "inn", 900), new("sees", "house", 800), new("sees", "forge", 500)] }, new("worse") { Relations = sign > 0 ? null : [new("sees", "inn", 900)] }] });
            Require(choice.Score == 700 * sign && choice.Choice == "lot" && Text(choice.Reasons) == Text(new PlaceReason[] { new("relationTo", "sees", sign > 0 ? 350 : 100) { Other = "inn" } }), $"{choice.Score}: {Text(choice.Reasons)}");
        }
    }

    // The same life in every step size, with saves in between and with old changes folded away.
    private static void AnyWay(string directory)
    {
        string? first = null;
        for (int way = 0; way < 6; way++)
        {
            var dice = new Random(741); string[] places = ["p0", "p1", "p2", "p3", "p4", "p5"];
            using var land = new Land(Path.Combine(directory, $"way-{way}.sim"), places, encoding: way switch { 2 => "br1", 3 or 4 or 5 => "br2", _ => null }, retain: way switch { 3 => 0, 4 => 3, 5 => 9, _ => null });
            land.Person(Ada, "p0"); land.Person(Ben, "p5"); land.Game.DefineRubric(new("r", 1) { Relations = [new("sees") { Points = 2 }, new("hears") { Incoming = true, Max = 800, Points = -1 }, new("sees") { Incoming = true, SiteId = "p3", Points = 5 }] });
            var life = new List<string>();
            for (int step = 0; step < 60; step++)
            {
                string from = places[dice.Next(6)], to = places[dice.Next(6)]; if (from != to) land.Relate(from, dice.Next(2) == 0 ? "sees" : "hears", to, dice.Next(4) == 0 ? 0 : dice.Next(1, 1_001));
                if (step % 6 == 0) land.Game.SetCommitment(new(dice.Next(2) == 0 ? Ada : Ben, $"g{step}", "guild", 1, "play", land.Now, land.Now + 30, 50, "toy-" + places[dice.Next(6)]));
                land.To(land.Now + 3); if (way > 0 && step % 4 == way % 4) land.Again();
                foreach (string who in new[] { Ada, Ben }) life.Add($"{land.Now} {who} {land.At(who)} {Text(land.Game.KnownRelations(new(who, places)))} {Text(land.Ask(who, "r"))}");
            }
            string all = string.Join("\n", life); first ??= all; Require(all == first, $"Way {way}: {life.Zip(first.Split('\n')).FirstOrDefault(p => p.First != p.Second)}");
            Require(life.Count(l => l.Contains("\"Value\"", StringComparison.Ordinal)) > 60, "Setup: they get to know a lot.");
        }
    }

    private static void Saves(string directory)
    {
        foreach (int? retain in new int?[] { null, 1 })
        {
            using var land = new Land(Path.Combine(directory, $"saves-{retain}.sim"), ["hill", "camp", "road"], [new("sees", "camp", 300)], encoding: retain == null ? null : "br2", retain: retain);
            land.Person(Ada, "camp"); land.Relate("hill", "sees", "road", 800); land.Relate("road", "hears", "hill", 20); land.Visit(Ada, "hill"); land.Relate("road", "hears", "camp", 7);
            string once = land.Save(); land.Again(); Require(land.Save() == once, "Opening and saving it changed the save.");
            JsonObject World(JsonObject x) => x["behavior"]!["autonomy"]!.AsObject();
            JsonArray Of(JsonArray sites, string id) => sites.Single(s => (string?)s!["siteId"] == id)!["relations"]!.AsArray();
            void EachWay(Func<JsonObject, JsonArray> list)
            {
                foreach (var edit in new Action<JsonArray>[] { r => r.Clear(), r => r.RemoveAt(0), r => r[0]!["value"] = 0, r => r[0]!["value"] = 1_001, r => r[0]!["other"] = "moon", r => r[0]!["other"] = "hill", r => r[0]!["relation"] = " ", r => r[0]!["incoming"] = false,
                    r => r.Add(r[0]!.DeepClone()), r => { var first = r[0]!.DeepClone(); r.RemoveAt(0); r.Add(first); } })
                    land.Edited("Invalid behavior checkpoint.", x => edit(list(x)));
            }
            if (retain == null) land.Edited("Invalid behavior checkpoint.", x => Of(World(x)["setup"]!["sites"]!.AsArray(), "hill")[0]!["value"] = 301);
            else
            {
                EachWay(x => Of(World(x)["foldedMap"]!["sites"]!.AsArray(), "hill"));
                land.Change("retire", "road"); land.Relate("hill", "sees", "camp", 301); land.Relate("hill", "sees", "camp", 302);
                Require(World(SaveEdits.Text(land.Game.ExportCheckpointBytes()))["foldedMap"]!["retiredSites"]!.AsArray().Count == 1, "Setup: the road is gone.");
                land.Edited("Invalid behavior checkpoint.", x => { var sites = World(x)["foldedMap"]!["sites"]!.AsArray(); Of(sites, "hill").Add(new JsonObject { ["relation"] = "sees", ["other"] = "road", ["value"] = 5 }); sites.Single(s => (string?)s!["siteId"] == "road")!["relations"] = new JsonArray(new JsonObject { ["relation"] = "sees", ["other"] = "hill", ["value"] = 5, ["incoming"] = true }); });
            }
            JsonArray Sees(JsonObject x) => World(x)["minds"]![0]!["sightings"]!.AsArray().Single(s => (string?)s!["siteId"] == "hill")!["relations"]!.AsArray();
            foreach (var edit in new Action<JsonArray>[] { r => r.Clear(), r => r[0]!["value"] = 0, r => r[0]!["value"] = 1_001, r => r[0]!["other"] = "moon", r => r[0]!["other"] = "hill", r => r[0]!["relation"] = " ", r => r[0]!["incoming"] = false,
                r => r.Add(r[0]!.DeepClone()), r => { var first = r[0]!.DeepClone(); r.RemoveAt(0); r.Add(first); } })
                land.Edited("Invalid behavior checkpoint.", x => edit(Sees(x)));
            land.Edited("A row is empty.", x => Sees(x)[0] = null);
        }
    }

    private static void NothingNew(string directory)
    {
        using var land = new Land(Path.Combine(directory, "nothing.sim"), ["hill", "camp", "road"]); land.Person(Ada, "camp"); land.Visit(Ada, "hill"); land.Game.DefineRubric(new("r", 1) { Distance = -1 }); land.Ask(Ada, "r");
        Require(!land.Save().Contains("elation", StringComparison.Ordinal), "A world without relations has a word about them in its save.");
        land.Relate("hill", "sees", "road", 5); land.Relate("hill", "sees", "road", 0); land.Again(); Require(land.Knows(Ada, "hill") == "", "There and gone.");
    }
}
