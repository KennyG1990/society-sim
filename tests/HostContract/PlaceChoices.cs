#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>Everybody weighs places by their own character and takes one that's good enough for them (#471, #307).</summary>
internal static partial class PlaceChoicesContract
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Refused(string expected, Action act)
    {
        string answer = "accepted";
        try { act(); }
        catch (ArgumentException ex) { answer = ex.Message; }
        Require(answer.Contains(expected, StringComparison.Ordinal), $"Expected '{expected}', got '{answer}'.");
    }

    private static string Text(object value) => JsonSerializer.Serialize(value);

    internal static void Check(string directory)
    {
        CheckCrowd(directory);
        CheckTwins(directory);
        CheckLeaning(directory);
        CheckChildhood(directory);
        CheckBeginnings(directory);
        CheckPlain(directory);
        CheckEnough(directory);
        CheckKnowledge(directory);
        CheckRegions(directory);
        CheckForks(directory);
        CheckNeighbours(directory);
        CheckHomeNews(directory);
        CheckWhoHears(directory);
        CheckFamily(directory);
        CheckReasons(directory);
        CheckNesting(directory);
        CheckTables(directory);
        CheckRefusals(directory);
        foreach (string? encoding in new[] { null, "br1", "br2" }) CheckSaves(directory, encoding);
        CheckCopies(directory);
        CheckUnused(directory);
        Console.WriteLine("PASS: PlaceChoices (#471)");
    }

    private static HostManifest Manifest(string? encoding = null, int? retain = null) =>
        new(1, "places", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"])
        { Judgment = "exact",
            CheckpointEncoding = encoding,
            Compaction = encoding == "br2" ? new CompactionPolicy(8, 8, 8) { RetainHabitatChanges = retain } : null
        };

    /// <summary>A town whose people wander everywhere, because nobody ever finds anything to eat.</summary>
    private sealed class Town : IDisposable
    {
        private readonly bool doors;
        private readonly HostManifest manifest;
        internal readonly string Slot;
        internal EngineSession Game;
        internal long Now;
        internal int Map;
        private int errands;

        internal Town(string directory, string name, string[] places, string? encoding = null, int? retain = null, string[]? people = null, int retention = 100_000, HostManifest? manifest = null, bool host = false, bool doors = false)
        {
            this.manifest = manifest ??= Manifest(encoding, retain);
            Slot = Path.Combine(directory, $"choice-{name}-{encoding ?? "plain"}.sim");
            Game = EngineSession.Connect(manifest, Slot);
            Game.DefineNeed(new("food", 100, 1));
            Game.DefineResource(new("bread", 100));
            Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 60)]));
            this.doors = doors;
            if (doors)
            {
                Game.DefineNeed(new("company", 100, 0));
                Game.DefineResource(new("door", 1_000_000));
                Game.DefineAction(new("call", 1, "door", 1, 1, [new("company", 1)]));
                foreach (string p in places.Append("hub")) Game.SupplyTarget(new("door-" + p, "door", 1_000_000, 1));
            }
            string[] At(string place) => doors ? ["door-" + place] : [];
            Game.SetupAutonomy(new([new("hub", places, At("hub")), .. places.Select(p => new Site(p, ["hub"], At(p)))], Execution: host ? "host" : "sim", Retention: retention));
            foreach (string who in people ?? ["ada", "bob"]) Join(who);
        }

        internal void Join(string who, string home = "hub")
        {
            Game.BindActor(new(who, who, "worker"));
            Game.AddNeed(new(who, "food", 10));
            if (doors) Game.AddNeed(new(who, "company", 100));
            Game.EnrollActor(new(who, home, 80));
        }

        internal long Clock => Game.ReadAutonomy(new()).Tick;

        /// <summary>They have something to do there and aren't hungry, so they go.</summary>
        internal void Send(string who, string site)
        {
            if (Game.ReadBehavior(new(who)).Levels!.Any(l => l.NeedId == "food"))
                Game.ReportNeedDelta(new(manifest.World, $"meal{errands}", who, "food", 100, Clock, "host", "a meal"));
            Require(Game.SetCommitment(new(who, $"errand{++errands}", "guild", 1, "call", Clock, Clock + 60, 90, "door-" + site)), $"Setup: {who} is sent to {site}.");
        }

        internal void Change(string kind, string site, string? other = null, int? value = null) =>
            Require(Game.ReviseHabitat(new(++Map, kind, site, other) { Value = value }), $"{kind} {site} {other} was not applied.");

        internal void Advance(int ticks)
        {
            for (int i = 0; i < ticks; i++) Game.AdvanceAutonomy(new(++Now, 512, Game.ReadAutonomy(new()).Batch + 1));
        }

        internal void Reopen()
        {
            Game.Save();
            Game.Dispose();
            Game = EngineSession.Connect(manifest, Slot);
        }

        internal void Edited(string reason, Action<JsonObject> edit) => SaveEdits.Refuse(manifest, Slot, reason, edit);

        public void Dispose() => Game.Dispose();
    }

    private static Dictionary<string, int> Of(params (string Id, int Value)[] values) => values.ToDictionary(v => v.Id, v => v.Value);

    /// <summary>A session with people but without a map, for choices among offers.</summary>
    private static EngineSession People(string directory, string name, IEnumerable<string> people)
    {
        var game = EngineSession.Connect(Manifest(), Path.Combine(directory, $"choice-{name}.sim"));
        foreach (string who in people) game.BindActor(new(who, who, "worker"));
        return game;
    }

    // Ordinary differences, the same on every computer.
    private static int Spread(int seed, int range) => (int)((uint)seed * 2_654_435_761u >> 8) % (2 * range + 1) - range;

    private static PlaceOption[] Thirty() => [.. Enumerable.Range(0, 30).Select(i => new PlaceOption($"place{i:00}")
    {
        // The two best ones lack water. Everybody needs water.
        Attributes = Of(("water", i < 2 ? 0 : 3 + i % 4), ("quiet", i < 2 ? 100 : 50 + Spread(i + 1, 40)), ("view", i < 2 ? 100 : 50 + Spread(i + 101, 40)), ("space", 50 + Spread(i + 201, 40))),
        Ticks = 1 + i % 7
    })];

    private static readonly Rubric Settle = new("settle", 1)
    {
        Limits = [new("water", Min: 2)],
        Weights = [new("quiet", 10) { Leanings = Of(("calm", 150)) }, new("view", 10) { Leanings = Of(("dreamy", 150)) }, new("space", 10) { Leanings = Of(("frugal", -150)) }],
        Distance = -20, Chance = 200, Enough = new(1_200, 2_600, 3, 30) { Patience = "patient" }
    };

    private static void Character(EngineSession game, string who, int seed) => Require(game.SetCharacter(new(who, 1)
    {
        Leanings = Of(("calm", Spread(seed * 4 + 1, 100)), ("dreamy", Spread(seed * 4 + 2, 100)), ("frugal", Spread(seed * 4 + 3, 100)), ("patient", Spread(seed * 4 + 4, 100)))
    }), "A character was not taken.");

    /// <summary>200 people with ordinary differences don't all want the same place, and nobody breaks a limit.</summary>
    private static void CheckCrowd(string directory)
    {
        string[] people = [.. Enumerable.Range(0, 200).Select(i => $"p{i}")];
        using var game = People(directory, "crowd", people);
        game.DefineRubric(Settle);
        for (int i = 0; i < people.Length; i++) Character(game, people[i], i);
        var places = Thirty();
        var picks = people.Select(p => game.ChoosePlace(new(p, "settle") { Options = places })).ToArray();
        Require(picks.All(p => p.Choice != null && p.Known == 30 && p.Allowed == 28 && places.Single(x => x.OptionId == p.Choice).Attributes!["water"] >= 2), "Somebody took a place without water.");
        // What a rubric without anything personal calls the best one.
        string best = places.Where(p => p.Attributes!["water"] >= 2).OrderByDescending(p => 10 * (p.Attributes!["quiet"] + p.Attributes["view"] + p.Attributes["space"]) - 20 * p.Ticks!.Value).First().OptionId;
        Require(picks.Count(p => p.Choice == best) is > 0 and < 40, $"{picks.Count(p => p.Choice == best)} of 200 took the best place.");
        // The same on every computer. This changes only when the rule for choosing does.
        string all = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join(' ', picks.Select(p => $"{p.Choice}:{p.Score}")))))[..16];
        Require(all == "a82383e75b606215", $"The choices of 200 people are {all}.");
        Require(picks.Select(p => p.Choice).Distinct().Count() >= 10, "Everybody ended up in the same few places.");
        Require(picks.Select(p => p.Looked).Distinct().Count() >= 5, "Everybody looked at the same number of places.");
        Require(people.Select((p, i) => Text(game.ChoosePlace(new(p, "settle") { Options = places })) == Text(picks[i])).All(x => x), "Asking again gave another answer.");
        Require(people.Select((p, i) => Text(game.ChoosePlace(new(p, "settle") { Options = [.. places.Reverse()] })) == Text(picks[i])).All(x => x), "The order of the offers changed the answer.");
    }

    /// <summary>Two people with the same leanings differ by their own chance and nothing else.</summary>
    private static void CheckTwins(string directory)
    {
        string[] twins = [.. Enumerable.Range(0, 40).Select(i => $"twin{i}")];
        using var game = People(directory, "twins", twins);
        game.DefineRubric(Settle);
        game.DefineRubric(Settle with { RubricId = "sober", Chance = null });
        foreach (string who in twins) Character(game, who, 7);
        var places = Thirty();
        PlaceChoice Ask(string who, string rubric) => game.ChoosePlace(new(who, rubric) { Options = places, Explain = true });
        var sober = twins.Select(t => Ask(t, "sober") with { ActorId = "twin" }).Select(Text).Distinct().Count();
        Require(sober == 1, "Twins without chance gave different answers.");
        var lucky = twins.Select(t => Ask(t, "settle")).ToArray();
        Require(lucky.Select(l => l.Choice).Distinct().Count() > 1, "Chance never made a difference.");
        var plain = game.ChoosePlace(new(twins[0], "sober") { Options = places, Explain = true, Urgency = 0 }).Places!.ToDictionary(p => p.Id, p => p.Score);
        var luck = new List<long>();
        foreach (var place in lucky.SelectMany(l => l.Places!))
        {
            long own = place.Parts.Where(p => p.Kind == "chance").Sum(p => p.Points);
            luck.Add(own);
            Require(Math.Abs(own) <= 200 && (!plain.TryGetValue(place.Id, out long score) || place.Score - own == score), $"Chance counted {own} at {place.Id}, or something else differed.");
        }
        Require(luck.Min() < -150 && luck.Max() > 150 && Math.Abs(luck.Average()) < 25, $"Chance is lopsided: from {luck.Min()} to {luck.Max()}, on average {luck.Average()}.");
        Require(lucky.Select(l => string.Join(' ', l.Places!.Select(p => p.Id))).Distinct().Count() > 1, "Everybody looked at the same places.");
    }

    /// <summary>Turning one leaning around moves the average choice, up to wanting the opposite.</summary>
    private static void CheckLeaning(string directory)
    {
        string[] people = [.. Enumerable.Range(0, 100).Select(i => $"p{i}")];
        using var game = People(directory, "leaning", people);
        game.DefineRubric(new("rest", 1) { Weights = [new("quiet", 10) { Leanings = Of(("calm", 200)) }], Chance = 100 });
        var places = Thirty()[2..];
        double Average(int calm, int revision)
        {
            foreach (string who in people) game.SetCharacter(new(who, revision) { Leanings = Of(("calm", calm)) });
            return people.Average(p => places.Single(x => x.OptionId == game.ChoosePlace(new(p, "rest") { Options = places }).Choice).Attributes!["quiet"]);
        }
        double calm = Average(100, 1), even = Average(0, 2), blank = Average(-50, 3), lively = Average(-100, 4);
        Require(calm > 80 && even > 70 && blank is > 35 and < 65 && lively < 20, $"Quiet: {calm} for calm people, {even} for ordinary ones, {blank} for those who don't mind, {lively} for lively ones.");
    }

    /// <summary>People like the kind of place they grew up in, and it doesn't matter how often anybody asks.</summary>
    private static void CheckChildhood(string directory)
    {
        using var asked = new Town(directory, "asked", ["wood", "shore"], people: ["stayed", "early", "late", "never"]);
        using var quiet = new Town(directory, "quiet", ["wood", "shore"], people: ["stayed", "early", "late", "never"]);
        var childhood = new Upbringing(16, 4, 20);
        foreach (var town in new[] { asked, quiet })
        {
            town.Game.DefineRubric(new("home", 1) { Kinds = 100 });
            foreach (string who in new[] { "stayed", "early", "late", "never" })
            {
                town.Game.SetCharacter(new(who, 1) { Upbringing = childhood });
                town.Game.ReportHome(new(who, 1, 0, who == "never" ? "shore" : "wood", who == "never" ? ["open"] : ["wooded", "damp"]));
            }
            for (int t = 1; t <= 40; t++)
            {
                town.Advance(1);
                if (t == 4) town.Game.ReportHome(new("early", 2, t, "shore", ["open", "damp"]));
                if (t == 30) town.Game.ReportHome(new("late", 2, t, "shore", ["open", "damp"]));
                if (town == asked)
                    foreach (string who in new[] { "stayed", "early", "late", "never" })
                    {
                        town.Game.CharacterStatus(new(who));
                        town.Game.ChoosePlace(new(who, "home") { Options = [] });
                    }
                if (town == asked && t == 20) town.Reopen();
            }
        }
        Dictionary<string, int> Likings(Town town, string who) => town.Game.CharacterStatus(new(who)).Likings;
        foreach (string who in new[] { "stayed", "early", "late", "never" })
            Require(Text(Likings(asked, who)) == Text(Likings(quiet, who)), $"Asking changed what {who} likes.");
        // Everybody counts 16 formative ticks fourfold and 24 plain ones: 88. The first likings weigh 20.
        Require(Text(Likings(quiet, "stayed")) == Text(Of(("damp", 100 * 88 / 108), ("wooded", 100 * 88 / 108))), $"Stayed: {Text(Likings(quiet, "stayed"))}.");
        Require(Text(Likings(quiet, "early")) == Text(Of(("damp", 81), ("open", 100 * (12 * 4 + 24) / 108), ("wooded", 100 * 16 / 108))), $"Moved early: {Text(Likings(quiet, "early"))}.");
        Require(Text(Likings(quiet, "late")) == Text(Of(("damp", 81), ("open", 100 * 10 / 108), ("wooded", 100 * (64 + 14) / 108))), $"Moved late: {Text(Likings(quiet, "late"))}.");
        Require(!Likings(quiet, "never").ContainsKey("wooded"), "Somebody likes what they never saw.");
        // The choice follows.
        PlaceOption[] homes = [new("cabin") { Kinds = ["wooded"] }, new("dune") { Kinds = ["open"] }];
        foreach (var (who, home, points) in new[] { ("stayed", "cabin", 81), ("late", "cabin", 72), ("early", "dune", 66), ("never", "dune", 81) })
        {
            var pick = quiet.Game.ChoosePlace(new(who, "home") { Options = homes });
            Require(pick.Choice == home && pick.Score == points, $"{who} chose {pick}.");
        }
    }

    /// <summary>First likings come from the parents, and what the host says about the child goes first.</summary>
    private static void CheckBeginnings(string directory)
    {
        using var game = People(directory, "parents", ["ada", "bob", "cid", "dee", "eve"]);
        game.SetCharacter(new("ada", 1) { Likings = Of(("wooded", 90), ("damp", -30)) });
        game.SetCharacter(new("bob", 1) { Likings = Of(("wooded", 40), ("open", 61)) });
        game.SetCharacter(new("cid", 1) { Parents = ["bob", "ada"] });
        game.SetCharacter(new("dee", 1) { Parents = ["ada"], Likings = Of(("damp", 10)) });
        Require(Text(game.CharacterStatus(new("cid")).Likings) == Text(Of(("damp", -15), ("open", 30), ("wooded", 65))), $"Of two parents: {Text(game.CharacterStatus(new("cid")).Likings)}.");
        Require(Text(game.CharacterStatus(new("dee")).Likings) == Text(Of(("damp", 10), ("wooded", 90))), $"Of one parent: {Text(game.CharacterStatus(new("dee")).Likings)}.");
        foreach (bool host in new[] { false, true }) CheckEnded(directory, host);
    }

    /// <summary>
    /// A place shapes somebody as long as they live there. Death, retirement and leaving for good end that, whichever of them it was,
    /// and also while the module that heard of it is off.
    /// </summary>
    private static void CheckEnded(string directory, bool host)
    {
        using var town = new Town(directory, $"ended-{host}", [], people: ["mum", "nan"], host: host);
        foreach (string who in new[] { "aunt", "gran", "far", "late", "twin" }) town.Game.BindActor(new(who, who, "elder"));
        town.Game.BindActor(new("kid", "kid", "child"));
        foreach (string who in new[] { "mum", "gran", "far" }) town.Game.RecordLifecycle(new($"here-{who}", 0, who, "arrive"));
        string[] old = ["mum", "aunt", "gran", "nan", "far", "twin"];
        foreach (string who in old)
        {
            town.Game.SetCharacter(new(who, 1) { Upbringing = new(0, 1, 100) });
            town.Game.ReportHome(new(who, 1, 0, "hub", ["wooded"]));
        }
        string All() => string.Join(" ", old.Select(who => town.Game.CharacterStatus(new(who)).Likings["wooded"]));
        town.Advance(10);
        Require(All() == "9 9 9 9 9 9", $"Setup: {All()}.");
        if (host) town.Game.RetireActor(new("places", "ends-mum", "mum", 1, 0, 10, "gone"));
        else town.Game.RecordLifecycle(new("dies-mum", 10, "mum", "death"));
        town.Game.RecordLifecycle(new("dies-gran", 10, "gran", "death"));
        // Somebody who moves away can come back, so the engine goes by the last report.
        town.Game.RecordLifecycle(new("goes-far", 10, "far", "migrate"));
        town.Game.RecordSocial(new("exit-aunt", 10, "aunt", "exit"));
        Require(All() == "9 9 9 9 9 9", $"At the end: {All()}.");
        // After 11 ticks it's still 9. After 12 it would be 10.
        town.Advance(1);
        town.Game.RecordSocial(new("exit-twin", 11, "twin", "exit"));
        town.Advance(199);
        // Somebody else leaves much later.
        town.Game.RecordSocial(new("exit-late", 210, "late", "exit"));
        Require(All() == "9 9 9 67 67 9", $"Later: {All()}. A place still shapes somebody who died or left.");
        town.Game.SetCharacter(new("kid", 1) { Parents = ["mum", "gran"] });
        string Kid() => Text(town.Game.CharacterStatus(new("kid")).Likings);
        Require(Kid() == Text(Of(("wooded", 9))), $"The child begins with {Kid()}.");
        town.Reopen();
        Require(All() == "9 9 9 67 67 9" && Kid() == Text(Of(("wooded", 9))), $"After reopening: {All()}, {Kid()}.");
        town.Game.Save();
        town.Game.Dispose();
        town.Game = EngineSession.Connect(Manifest() with { Enable = ["identity", "behavior"] }, town.Slot);
        Require(All() == "9 9 9 67 67 9", $"With social switched off: {All()}.");

        // Without social, only the record of the retirement says when it was.
        if (host)
        {
            using var few = new Town(directory, "ended-few", [], people: ["mum", "nan"], manifest: Manifest() with { Enable = ["identity", "behavior"] }, host: true);
            few.Game.SetCharacter(new("mum", 1) { Upbringing = new(0, 1, 100) });
            few.Game.ReportHome(new("mum", 1, 0, "hub", ["wooded"]));
            few.Advance(10);
            few.Game.RetireActor(new("places", "ends-mum", "mum", 1, 0, 10, "gone"));
            few.Advance(100);
            Require(few.Game.CharacterStatus(new("mum")).Likings["wooded"] == 9, "Without social, a place still shapes somebody who has retired.");
        }

        // A clock that nobody shares with behavior can be behind. Then the last home doesn't count at all.
        using var slow = new Town(directory, $"slow-{host}", [], people: ["nan"], host: host);
        slow.Game.BindActor(new("gran", "gran", "elder"));
        slow.Game.RecordLifecycle(new("here-gran", 0, "gran", "arrive"));
        slow.Game.SetCharacter(new("gran", 1) { Upbringing = new(0, 1, 100) });
        slow.Game.ReportHome(new("gran", 1, 0, null, ["wooded"]));
        slow.Advance(10);
        slow.Game.ReportHome(new("gran", 2, 10, "hub", ["open"]));
        slow.Game.RecordLifecycle(new("dies-gran", 4, "gran", "death"));
        slow.Advance(5);
        Require(Text(slow.Game.CharacterStatus(new("gran")).Likings) == Text(Of(("open", 0), ("wooded", 9))), $"She died before the last report: {Text(slow.Game.CharacterStatus(new("gran")).Likings)}.");
    }

    /// <summary>Without anything personal, the highest score wins and the lower ID breaks a tie (#307).</summary>
    private static void CheckPlain(string directory)
    {
        using var game = People(directory, "plain", ["ada", "bob"]);
        Rubric rubric = new("plain", 1) { Limits = [new("depth", Max: 5), new("width", 2, 8)], Weights = [new("light", 3), new("depth", -2)], Distance = -1 };
        game.DefineRubric(rubric);
        game.DefineRubric(rubric with { RubricId = "endless", Enough = new(0, 1_000_000_000_000, 1, 2_048) { Patience = "patient" } });
        game.SetCharacter(new("ada", 1) { Leanings = Of(("patient", 100)) });
        int ties = 0;
        for (int round = 0; round < 1_000; round++)
        {
            var places = Enumerable.Range(0, 12).Select(i => new PlaceOption($"o{(i * 7 + round) % 12:00}")
                { Attributes = Of(("light", 4 + Spread(round * 31 + i, 4)), ("depth", 4 + Spread(round * 37 + i, 3)), ("width", 5 + Spread(round * 41 + i, 5))), Ticks = 2 + Spread(round * 43 + i, 2) }).ToArray();
            long Score(PlaceOption p) => 3 * p.Attributes!["light"] - 2 * p.Attributes["depth"] - p.Ticks!.Value;
            var fit = places.Where(p => p.Attributes!["depth"] <= 5 && p.Attributes["width"] is >= 2 and <= 8).OrderByDescending(Score).ThenBy(p => p.OptionId, StringComparer.Ordinal).ToArray();
            if (fit.Length > 1 && Score(fit[0]) == Score(fit[1])) ties++;
            foreach (string id in new[] { "plain", "endless" })
            {
                var pick = game.ChoosePlace(new("ada", id) { Options = places });
                Require(pick.Choice == fit.FirstOrDefault()?.OptionId && pick.Allowed == fit.Length && pick.Looked == fit.Length &&
                    (fit.Length == 0 ? pick.Blocker == "limits" && pick.Score == null : pick.Score == Score(fit[0]) && pick.Blocker == null), $"Round {round}, {id}: {pick}.");
            }
        }
        Require(ties > 20, $"Only {ties} rounds had a tie.");
        Require(game.ChoosePlace(new("bob", "plain") { Options = [] }) is { Choice: null, Score: null, Blocker: "unknown", Known: 0, Reasons.Length: 0 }, "Nothing to choose from is unknown.");
        // An attribute that nobody knows never passes a limit, and counts nothing otherwise.
        Require(game.ChoosePlace(new("bob", "plain") { Options = [new("a") { Attributes = Of(("light", 9)) }] }) is { Choice: null, Blocker: "limits", Known: 1, Allowed: 0 }, "An unknown attribute passed a limit.");
        Require(game.ChoosePlace(new("bob", "plain") { Options = [new("a") { Attributes = Of(("depth", 5), ("width", 2)) }, new("b") { Attributes = Of(("depth", 6), ("width", 5), ("light", 90)) }, new("c") { Attributes = Of(("depth", 0), ("width", 9), ("light", 90)) }, new("d") { Attributes = Of(("depth", 0), ("width", 1), ("light", 90)) }] })
            is { Choice: "a", Score: -10, Allowed: 1 }, "The bounds of a limit are allowed, and nothing beyond them.");
    }

    /// <summary>Patience and urgency decide what's good enough and how many places somebody looks at.</summary>
    private static void CheckEnough(string directory)
    {
        using var game = People(directory, "enough", ["hasty", "even", "patient"]);
        game.DefineRubric(new("pick", 1) { Weights = [new("worth", 1)], Enough = new(10, 90, 2, 10) { Patience = "patient" } });
        game.SetCharacter(new("hasty", 1) { Leanings = Of(("patient", -100)) });
        game.SetCharacter(new("patient", 1) { Leanings = Of(("patient", 100)) });
        // The further away, the better.
        PlaceOption[] places = [.. Enumerable.Range(0, 20).Select(i => new PlaceOption($"o{i:00}") { Attributes = Of(("worth", 5 + 4 * i)), Ticks = i })];
        void Expect(string who, int urgency, long mark, int looked, string choice)
        {
            var pick = game.ChoosePlace(new(who, "pick", urgency) { Options = places });
            Require(pick.Mark == mark && pick.Looked == looked && pick.Choice == choice, $"{who} at urgency {urgency}: {pick}.");
        }
        Expect("hasty", 0, 10, 2, "o01");
        Expect("hasty", 100, 10, 2, "o01");
        Expect("even", 0, 50, 6, "o05");
        Expect("even", 50, 30, 4, "o03");
        Expect("patient", 0, 90, 10, "o09");
        Expect("patient", 50, 50, 6, "o05");
        Expect("patient", 100, 10, 2, "o01");
        // The first one that passes the mark ends it, even if a better one is next.
        places = [new("near") { Attributes = Of(("worth", 50)), Ticks = 1 }, new("next") { Attributes = Of(("worth", 80)), Ticks = 2 }];
        Expect("even", 0, 50, 1, "near");
        Expect("patient", 0, 90, 2, "next");
        // If nothing passes, it's the best of those they looked at.
        places = [new("near") { Attributes = Of(("worth", 9)), Ticks = 1 }, new("next") { Attributes = Of(("worth", 8)), Ticks = 2 }, new("last") { Attributes = Of(("worth", 9)), Ticks = 3 }];
        Expect("hasty", 0, 10, 2, "near");
        Expect("even", 0, 50, 3, "last");
    }

    /// <summary>People only know the places they saw, and what was there when they looked.</summary>
    private static void CheckKnowledge(string directory)
    {
        using var town = new Town(directory, "known", ["north", "south", "west"], people: ["ada"]);
        var game = town.Game;
        town.Change("measure", "hub", "quiet", 10);
        town.Change("measure", "north", "quiet", 50);
        town.Change("measure", "south", "quiet", 90);
        game.DefineRubric(new("rest", 1) { Weights = [new("quiet", 1)], Distance = -1 });
        game.DefineRubric(new("strict", 1) { Limits = [new("quiet", Min: 1)] });
        PlaceChoice Ask(string who = "ada", string rubric = "rest", params string[] only) => game.ChoosePlace(new(who, rubric) { SiteIds = only.Length == 0 ? null : only, Explain = true });
        Require(Ask() is { Choice: "hub", Score: 10, Known: 1 }, $"She sees where she is, and nothing else yet: {Ask()}.");
        town.Advance(1);
        Require(Ask() is { Choice: "north", Score: 50, Known: 2 }, $"Somebody chose a place that they haven't seen: {Ask()}.");
        Require(Ask(only: "south") is { Choice: null, Blocker: "unknown", Known: 0 }, "Naming a place doesn't make it known.");
        town.Advance(12);
        Require(Ask() is { Choice: "south", Score: >= 88, Known: 4 }, $"After looking around: {Ask()}.");
        Require(Ask(rubric: "strict") is { Known: 4, Allowed: 3 }, "West has no such attribute.");
        // Whoever can't stand noise doesn't take a place that they know nothing about.
        game.DefineRubric(new("low", 1) { Limits = [new("noise", Max: 5)] });
        PlaceOption silent = new("silent") { Attributes = Of(("noise", 0)) }, unsaid = new("unsaid") { Attributes = Of(("quiet", 9)) };
        Require(game.ChoosePlace(new("ada", "low") { Options = [unsaid, silent, new("bare")] }) is { Choice: "silent", Allowed: 1 }, "An unknown attribute passed a limit.");
        Require(Ask(only: ["south", "west"]) is { Choice: "south", Known: 2 }, "Only the named places count.");
        Require(game.ChoosePlace(new("ada", "rest") { SiteIds = [] }) is { Choice: null, Blocker: "unknown", Known: 0 }, "An empty list of places stood for all of them.");
        // The host gives the same answer when it names the same places itself.
        var seen = Ask();
        var offers = seen.Places!.Select(p => new PlaceOption(p.Id) { Attributes = p.Parts.Any(x => x.Kind == "attribute") ? Of(("quiet", (int)p.Parts.Single(x => x.Kind == "attribute").Points)) : null, Ticks = -(int)p.Parts.Where(x => x.Kind == "distance").Sum(x => x.Points) }).ToArray();
        Require(Text(game.ChoosePlace(new("ada", "rest") { Options = offers, Explain = true })) == Text(seen), "The same places as offers gave another answer.");

        // Nobody tells them what changed while they were away.
        string here = game.ReadAutonomy(new("ada")).Actor!.Place;
        string away = here == "north" ? "south" : "north";
        int before = away == "north" ? 50 : 90;
        town.Change("measure", away, "quiet", 1);
        long Quiet(string who, string site) => Ask(who).Places!.Single(p => p.Id == site).Parts.Where(p => p.Kind == "attribute").Sum(p => p.Points);
        Require(Quiet("ada", away) == before, "Somebody knew about a change that they didn't see.");
        town.Join("new", away);
        Require(Quiet("ada", away) == before && Quiet("new", away) == 1, "Somebody who is there sees it.");
        town.Change("measure", away, "quiet", 2);
        Require(Quiet("ada", away) == before && Quiet("new", away) == 2, "They see it the moment it changes.");
        town.Advance(1);
        town.Change("measure", away, "quiet", 1);
        Require(Quiet("ada", away) == before && Quiet("new", away) == 2, "Somebody who left knows it as it was.");
        town.Change("measure", away, "quiet", 2);
        game.SupplyTarget(new("gate", "bread", 100, 1));
        town.Change("attach", away, "gate");
        town.Change("unmeasure", "hub", "quiet");
        town.Reopen();
        game = town.Game;
        Require(Quiet("ada", away) == before && Quiet("new", away) == 2, "Reopening changed what people know.");

        // They still know the place, but not a way there. A retired one is gone for everybody who has heard of it.
        string left = away == "north" ? "south" : "north";
        Require(here == "hub" && Ask(only: [left, "west"]).Known == 2, "Setup: somebody at the hub knows both.");
        town.Change("disconnect", "hub", left);
        town.Change("retire", "west");
        town.Advance(1);
        Require(Ask(only: left).Blocker == "unknown" && Ask(only: "west").Blocker == "unknown" && Ask().Known == 2, "Somebody chose a place that they can't get to.");
        // Memories of places fade like everywhere else, also on a long way. The place where they are is always as it is now.
        using var brief = new Town(directory, "brief", ["north", "south", "west"], people: ["ada"], retention: 5);
        brief.Game.DefineRubric(new("rest", 1));
        brief.Game.DefineRubric(new("noted", 1) { Weights = [new("quiet", 1)] });
        brief.Change("disconnect", "hub", "south");
        Require(brief.Game.ReviseHabitat(new(++brief.Map, "connect", "hub", "south", 9)), "Setup: a long way.");
        int forgotten = 0, late = 0, ate = 0, rested = 0;
        string? trip = null;
        long remembered = 0;
        var last = new Dictionary<string, int>();
        brief.Game.SupplyTarget(new("shelf", "bread", 100, 1));
        for (int t = 1; t <= 90; t++)
        {
            // After a while, there's something to eat. Then she stays for a bit, and her memories fade there, too.
            if (t == 41) brief.Change("attach", "hub", "shelf");
            brief.Advance(1);
            var ada = brief.Game.ReadAutonomy(new("ada")).Actor!;
            string place = ada.Place;
            bool leaves = ada.Step is { } step && step.Destination != place;
            if (leaves && ada.Step!.Token != trip) (trip, remembered) = (ada.Step.Token, last.GetValueOrDefault(place));
            brief.Change("measure", place, "quiet", last[place] = t);
            long knows = brief.Game.ChoosePlace(new("ada", "noted") { SiteIds = [place] }).Score!.Value;
            Require(knows == (leaves ? remembered : t), $"Tick {t}: {place} is {t}, was {remembered} when she left, and she knows {knows}.");
            if (leaves && t - ada.Sightings.Single(s => s.SiteId == place).Tick >= 5) late++;
            if (ada.Step?.ActionId != null) ate++;
            if (ada.Step == null && ada.Sightings.Any(s => s.SiteId != place && t - s.Tick >= 5)) rested++;
            foreach (string site in new[] { "hub", "north", "south", "west" })
            {
                var note = brief.Game.KnownSite(new("ada", site));
                bool known = brief.Game.ChoosePlace(new("ada", "rest") { SiteIds = [site] }).Known == 1;
                Require(known == (note.State == "here" || note is { State: "reachable", LastVisit: not null }), $"Tick {t}: {site} is {note}, but known is {known}.");
                if (t > 7 && !known) forgotten++;
            }
        }
        Require(forgotten >= 20 && late >= 3 && ate > 0 && rested > 0, $"Setup: she forgot {forgotten} times, was on a long way {late} times, ate {ate} times and rested {rested} times.");

        // Ada is on her way for 50 ticks. She doesn't see what happens behind her, but Eve does.
        using var road = new Town(directory, "road", [], people: ["ada"]);
        road.Change("add", "south");
        road.Change("measure", "hub", "quiet", 10);
        Require(road.Game.ReviseHabitat(new(++road.Map, "connect", "hub", "south", 50)) && road.Game.ReviseHabitat(new(++road.Map, "connect", "south", "hub", 50)), "Setup: a long road.");
        road.Game.DefineRubric(new("noted", 1) { Weights = [new("quiet", 1)] });
        long? Hub(string who) => road.Game.ChoosePlace(new(who, "noted") { SiteIds = ["hub"] }).Score;
        road.Advance(20);
        Require(road.Game.ReadAutonomy(new("ada")).Actor is { Place: "hub", Step.Destination: "south" }, "Setup: she's on her way.");
        road.Change("measure", "hub", "quiet", 90);
        road.Join("eve");
        for (int i = 0; i < 3; i++)
        {
            Require(Hub("ada") == 10, $"Tick {road.Now}: she knows {Hub("ada")}, but she hasn't been back.");
            if (i == 0) Require(Hub("eve") == 90, "Eve is there.");
            if (i == 1) road.Reopen();
            road.Advance(15);
        }
        Require(road.Game.ReadAutonomy(new("ada")).Actor!.Place == "south", "Setup: she has arrived.");
    }

    /// <summary>Nobody picks a place in a region where they may not do anything.</summary>
    private static void CheckRegions(string directory)
    {
        var manifest = Manifest() with { Enable = ["identity", "behavior", "social", "regions"] };
        using var town = new Town(directory, "region", ["club", "park"], people: ["ada"], manifest: manifest);
        town.Game.DefineRubric(new("any", 1) { Weights = [new("nice", 1)] });
        town.Change("measure", "club", "nice", 5);
        town.Advance(9);
        Require(town.Game.ChoosePlace(new("ada", "any")) is { Choice: "club", Known: 3 }, "Setup: the club is the nicest place.");
        town.Game.DefineRegion(new("def", town.Now, "members", SiteIds: ["club"]));
        town.Game.SetRegionPolicy(new("pol", town.Now, "members", GateOperations: true, AllowNeutralAccess: false));
        Require(town.Game.ChoosePlace(new("ada", "any")) is { Choice: not "club", Known: 2 }, "Somebody chose a place that they may not use.");
    }

    /// <summary>A trial copy of the world gives the same answers, and what happens there stays there.</summary>
    private static void CheckForks(string directory)
    {
        using var town = new Town(directory, "fork", ["east"], people: ["ada"]);
        var game = town.Game;
        game.DefineRubric(new("any", 1) { Chance = 50 });
        game.SetCharacter(new("ada", 1));
        town.Advance(4);
        string before = Text(game.ChoosePlace(new("ada", "any") { Explain = true }));
        using (var fork = game.Fork(new ForkOptions(MaxOperations: 3)))
        {
            Require(Text(fork.ChoosePlace(new("ada", "any") { Explain = true })) == before, "The copy gives another answer.");
            fork.DefineRubric(new("any", 2) { Chance = 60 });
            fork.SetCharacter(new("ada", 2) { Leanings = Of(("calm", 5)) });
            fork.ReportHome(new("ada", 1, town.Now, "east", ["open"]));
            foreach (Action more in new Action[] { () => fork.DefineRubric(new("other", 1)), () => fork.SetCharacter(new("ada", 3)), () => fork.ReportHome(new("ada", 2, town.Now)) })
            {
                string answer = "accepted";
                try { more(); }
                catch (InvalidOperationException ex) { answer = ex.Message; }
                Require(answer != "accepted", "A copy went over its budget.");
            }
        }
        Require(Text(game.ChoosePlace(new("ada", "any") { Explain = true })) == before && game.CharacterStatus(new("ada")) is { Revision: 1, Home: null }, "A trial changed the real world.");
    }

    /// <summary>Somebody they like draws them, somebody they don't like keeps them away, and nobody follows the dead.</summary>
    private static void CheckNeighbours(string directory)
    {
        using var town = new Town(directory, "near", ["east", "west"], people: [], doors: true);
        var game = town.Game;
        // Without a report, people live where they were enrolled.
        town.Join("ada", "east");
        foreach (string who in new[] { "friend", "foe" }) Stay(town, who, "east");
        game.SetCharacter(new("foe", 1));
        game.ReportHome(new("foe", 1, 0, "west"));
        game.RecordLifecycle(new("start", 0, "friend", "arrive"));
        game.DefineRubric(new("near", 1) { Peers = 1_000 });
        for (int i = 0; i < 3; i++) game.RecordSocial(new($"help{i}", 0, "friend", "help", "ada"));
        game.RecordSocial(new("lie", 0, "foe", "deception", "ada"));
        town.Advance(10);
        long At(string site) => game.ChoosePlace(new("ada", "near") { Explain = true }).Places!.Single(p => p.Id == site).Score;
        long east = At("east"), west = At("west");
        var pick = game.ChoosePlace(new("ada", "near"));
        Require(east > 0 && west < 0 && At("hub") == 0 && pick.Choice == "east", $"East {east}, west {west}.");
        // That the foe lives elsewhere speaks for the place, too.
        Require(Text(pick.Reasons) == Text(new PlaceReason[] { new("peer", "friend", east - east / 3), new("peer", "foe", -west / 3) }), $"The reasons are {Text(pick.Reasons)}.");
        // Offers name who's there, whether or not they have a home.
        var table = game.ChoosePlace(new("ada", "near") { Options = [new("t1") { Peers = ["foe"] }, new("t2") { Peers = ["friend", "foe"] }, new("t3")] });
        Require(table.Choice == (east + west > 0 ? "t2" : "t3"), $"At the tables: {table}.");
        // They move while Ada is away, and she hears of it when they meet again.
        void Go(string site)
        {
            town.Send("ada", site);
            Until(town, $"Ada is at the {site}", () => Is(town, "ada", site));
        }
        void Away() => Go("hub");
        void Meet() => Go("east");
        game.SetCharacter(new("friend", 1));
        Away();
        game.ReportHome(new("friend", 1, town.Clock, "west"));
        Require(At("east") == east && At("west") == west, "Ada knows of a move that nobody told her about.");
        Meet();
        Require(At("east") == 0 && At("west") == east + west, "A friend who moved still counts where they were.");
        Away();
        game.ReportHome(new("friend", 2, town.Clock));
        Meet();
        Require(At("west") == west && At("east") == 0, "A friend without a home counts somewhere.");
        Away();
        game.ReportHome(new("friend", 3, town.Clock, "east"));
        Meet();
        Require(At("east") == east, "A friend who came back doesn't count.");
        Away();
        game.RecordLifecycle(new("end", town.Clock, "friend", "death"));
        Require(At("east") == east, "Ada knows of a death that nobody told her about.");
        Meet();
        Require(At("east") == 0, "The home of somebody who died still draws people.");
        Refused("Unknown, departed, in-transit or retired actor.", () => game.ChoosePlace(new("friend", "near")));
        Refused("Unknown, departed, in-transit or retired actor.", () => game.ReportHome(new("friend", 4, town.Clock)));
        CheckGone(directory);
    }

    /// <summary>People can be gone in more than one way, and somebody on a journey can't settle anywhere.</summary>
    private static void CheckGone(string directory)
    {
        using var town = new Town(directory, "gone", ["east", "west"], people: ["ben"], manifest: Manifest() with { Enable = ["identity", "behavior", "social", "network"] }, host: true);
        var game = town.Game;
        game.DefineRubric(new("near", 1) { Peers = 1_000 });
        // A child has a home, but isn't on the map and doesn't decide anything alone. It helped Ada before she came here.
        game.BindActor(new("kid", "kid", "child"));
        game.BindActor(new("ada", "ada", "worker"));
        game.RecordSocial(new("help1", 0, "kid", "help", "ada"));
        town.Join("ada");
        game.RecordLifecycle(new("born", 0, "kid", "arrive"));
        game.SetCharacter(new("kid", 1));
        game.ReportHome(new("kid", 1, 0, "hub"));
        long Hub() => game.ChoosePlace(new("ada", "near") { Explain = true }).Places!.Single(p => p.Id == "hub").Score;
        // Everything happens where she is, so she sees it.
        long kid = Hub();
        game.RecordSocial(new("help2", 0, "ben", "help", "ada"));
        Require(kid > 0 && Hub() == 2 * kid, $"Both draw her: {kid}, {Hub()}.");
        game.RecordLifecycle(new("gone", 0, "kid", "death"));
        Require(Hub() == kid, "The home of a child who died still draws people.");
        game.RetireActor(new("places", "left", "ben", 1, 0, 0, "gone"));
        Require(Hub() == 0, "The home of somebody who left still draws people.");
        Require(game.ChoosePlace(new("ada", "near") { Options = [new("inn") { Peers = ["kid", "ben"] }] }) is { Choice: "inn", Score: 0 }, "Somebody who is gone still draws people to an offer.");
        foreach (string place in new[] { "alpha", "beta" }) game.DefineSettlement(new($"def-{place}", 0, place));
        game.DefineRoute(new("def-road", 0, "road", "alpha", "beta", 2, 4));
        Require(game.DispatchCaravan(new("leave", 0, "caravan", "road", "alpha", "beta", "ada")), "Setup");
        Refused("Unknown, departed, in-transit or retired actor.", () => game.ChoosePlace(new("ada", "near")));
    }

    /// <summary>A weight can follow the likings and experiences with a kind of activity.</summary>
    private static void CheckFamily(string directory)
    {
        using var town = new Town(directory, "family", ["east"], people: ["ada", "bob"]);
        var game = town.Game;
        game.DefineAction(new("cast", 1, "bread", 1, 1, [new("food", 60)]) { Family = "fishing" });
        game.DefineRubric(new("spot", 1) { Weights = [new("water", 100) { Family = "fishing" }, new("view", 100)] });
        game.SetInclination(new("ada", "fishing", 100, 1, 0, "host"));
        PlaceOption[] spots = [new("pond") { Attributes = Of(("water", 10)) }, new("hill") { Attributes = Of(("view", 12)) }];
        Require(game.ChoosePlace(new("ada", "spot") { Options = spots }).Choice == "pond" && game.ChoosePlace(new("bob", "spot") { Options = spots }) is { Choice: "hill", Score: 1_200 }, "Somebody who likes fishing takes the pond.");
    }

    /// <summary>The reasons say what sets the place apart, strongest first, and never name chance.</summary>
    private static void CheckReasons(string directory)
    {
        using var game = People(directory, "reasons", ["ada"]);
        game.DefineRubric(new("why", 1) { Weights = [new("a", 1), new("b", 1), new("c", 1), new("d", 1), new("e", 1)], Distance = -1, Chance = 500 });
        game.DefineRubric(new("calm", 1) { Weights = [new("a", 1), new("b", 1), new("c", 1), new("d", 1), new("e", 1)], Distance = -1 });
        PlaceOption[] places =
        [
            new("one") { Attributes = Of(("a", 900), ("b", 500), ("c", 300), ("d", 700), ("e", 20)), Ticks = 10 },
            new("two") { Attributes = Of(("a", 900), ("b", 100), ("c", 0), ("d", 100), ("e", 80)), Ticks = 110 },
        ];
        var pick = game.ChoosePlace(new("ada", "calm") { Options = places });
        // "a" is the largest number, but it's the same everywhere. "e" speaks against it.
        Require(Text(pick.Reasons) == Text(new PlaceReason[] { new("attribute", "d", 300), new("attribute", "b", 200), new("attribute", "c", 150) }), $"The reasons are {Text(pick.Reasons)}.");
        Require(pick is { Choice: "one", Score: 2_410, Places: null, Mark: null }, $"The choice is {pick}.");
        places[0] = places[0] with { Attributes = Of(("a", 900), ("d", 700)) };
        places[1] = places[1] with { Attributes = Of(("a", 900), ("d", 100)) };
        Require(Text(game.ChoosePlace(new("ada", "calm") { Options = places }).Reasons) == Text(new PlaceReason[] { new("attribute", "d", 300), new("distance", "ticks", 50) }), "A short way is a reason too.");
        // With one place, it's what speaks for the place itself.
        Require(Text(game.ChoosePlace(new("ada", "calm") { Options = places[..1] }).Reasons) == Text(new PlaceReason[] { new("attribute", "a", 900), new("attribute", "d", 700) }), "One place has its own reasons.");
        var lucky = game.ChoosePlace(new("ada", "why") { Options = [new("x"), new("y")], Explain = true });
        Require(lucky.Reasons.Length == 0 && lucky.Places!.All(p => p.Parts is [{ Kind: "chance" }]), "Chance is no reason.");
    }

    /// <summary>Example: birds look for a place to nest.</summary>
    private static void CheckNesting(string directory)
    {
        using var town = new Town(directory, "nest", ["oak", "barn", "reed"], people: ["wren", "swift"]);
        var game = town.Game;
        foreach (var (site, height, cover, cats) in new[] { ("oak", 9, 6, 1), ("barn", 6, 9, 3), ("reed", 1, 8, 0) })
        {
            town.Change("measure", site, "height", height);
            town.Change("measure", site, "cover", cover);
            town.Change("measure", site, "cats", cats);
        }
        game.DefineRubric(new("nest", 1) { Limits = [new("cats", Max: 2)], Weights = [new("height", 10) { Leanings = Of(("bold", 150)) }, new("cover", 12)] });
        game.SetCharacter(new("wren", 1) { Leanings = Of(("bold", -100)) });
        game.SetCharacter(new("swift", 1) { Leanings = Of(("bold", 100)) });
        town.Advance(12);
        var wren = game.ChoosePlace(new("wren", "nest"));
        var swift = game.ChoosePlace(new("swift", "nest"));
        // 1·10·-50 % + 8·12 = 91, and 9·10·250 % + 6·12 = 297. The hub has no number for cats.
        Require(wren is { Choice: "reed", Score: 91, Known: 4, Allowed: 2 } && swift is { Choice: "oak", Score: 297 } && swift.Reasons[0].Id == "height", $"Wren: {wren}. Swift: {swift}.");
    }

    /// <summary>Example: a guest looks for a table.</summary>
    private static void CheckTables(string directory)
    {
        using var game = People(directory, "tables", ["guest", "singer"]);
        game.DefineRubric(new("table", 1) { Limits = [new("free", Min: 1)], Weights = [new("noise", -4) { Leanings = Of(("lively", -200)) }], Peers = 100, Distance = -5 });
        game.SetCharacter(new("singer", 1) { Leanings = Of(("lively", 100)) });
        PlaceOption[] tables =
        [
            new("bar") { Attributes = Of(("free", 1), ("noise", 9)), Ticks = 1 }, new("corner") { Attributes = Of(("free", 2), ("noise", 1)), Ticks = 3 }, new("fireside") { Attributes = Of(("free", 0), ("noise", 0)), Ticks = 1 }
        ];
        Require(game.ChoosePlace(new("guest", "table") { Options = tables }) is { Choice: "corner", Score: -19 } && game.ChoosePlace(new("singer", "table") { Options = tables }) is { Choice: "bar", Score: 31 }, "The guest wants quiet and the singer doesn't.");
    }

    /// <summary>A refused call says why and changes nothing. Repeating one that worked is fine.</summary>
    private static void CheckRefusals(string directory)
    {
        using var town = new Town(directory, "refused", ["east"]);
        var game = town.Game;
        Rubric good = new("r", 1) { Limits = [new("a", 1)], Weights = [new("b", 2) { Leanings = Of(("calm", 5), ("bold", 6)) }, new("c", 1)], Enough = new(1, 2) };
        Character ada = new("ada", 1) { Leanings = Of(("calm", 5), ("bold", 6)), Likings = Of(("wooded", 1)), Upbringing = new(5, 2, 3) };
        HomeReport home = new("ada", 1, 0, "east", ["wooded", "damp"]);
        Refused("Set the character of this actor first.", () => game.ReportHome(home));
        Refused("Unknown rubric 'r'.", () => game.ChoosePlace(new("ada", "r")));
        Refused("This actor has no character.", () => game.CharacterStatus(new("ada")));
        Require(game.DefineRubric(good) && game.SetCharacter(ada) && game.ReportHome(home), "Setup");
        town.Change("measure", "east", "quiet", 5);
        town.Change("add", "ruin");
        town.Change("retire", "ruin");
        Require(!game.DefineRubric(good with { Weights = [good.Weights![1], good.Weights[0] with { Leanings = Of(("bold", 6), ("calm", 5)) }] }) && !game.SetCharacter(ada with { Leanings = Of(("bold", 6), ("calm", 5)) }) &&
            !game.ReportHome(home with { Kinds = ["damp", "wooded"] }), "Repeating a call in another order isn't a conflict.");
        string Capture() { game.Save(); return SaveEdits.Read(town.Slot).ToJsonString(); }
        string before = Capture();
        void Rubrics(string expected, Rubric next) => Refused(expected, () => game.DefineRubric(next));
        Rubrics("Conflicting rubric version.", good with { Distance = 4 });
        Rubrics("Expected the next rubric version.", good with { Version = 3 });
        Rubrics("Expected the next rubric version.", good with { RubricId = "s", Version = 2 });
        var next = good with { Version = 2 };
        Rubrics("A limit needs a min or a max", next with { Limits = [new("a")] });
        Rubrics("A limit needs a min or a max", next with { Limits = [new("a", 2, 1)] });
        Rubrics("each for another attribute", next with { Limits = [new("a", 1), new("a", 2)] });
        Rubrics("each for another attribute", next with { Weights = [new("a", 1), new("a", 2)] });
        Rubrics("up to 32 limits and weights", next with { Weights = [.. Enumerable.Range(0, 33).Select(i => new RubricWeight($"a{i}", 1))] });
        Rubrics("Points go up to 1000000.", next with { Weights = [new("a", 1_000_001)] });
        Rubrics("Points go up to 1000000.", next with { Peers = -1_000_001 });
        Rubrics("Chance can't be negative.", next with { Chance = -1 });
        Rubrics("The effects of leanings go from -1000 to 1000.", next with { Weights = [new("a", 1) { Leanings = Of(("calm", 1_001)) }] });
        foreach (var bad in new EnoughRule[] { new(2, 1), new(1, 2, 0), new(1, 2, 3, 2), new(1, 2, 1, 2_049), new(1, long.MaxValue), new(long.MinValue, 1) }) Rubrics("Invalid rule for enough.", next with { Enough = bad });

        void Characters(string expected, Character c) => Refused(expected, () => game.SetCharacter(c));
        Characters("Conflicting character revision.", ada with { Leanings = null });
        Characters("Expected the next character revision.", ada with { Revision = 3 });
        Characters("Only leanings and home attachment can change after the first revision.", new("ada", 2) { Likings = Of(("open", 1)) });
        Characters("Only leanings and home attachment can change after the first revision.", new("ada", 2) { Parents = ["bob"] });
        Characters("Only leanings and home attachment can change after the first revision.", new("ada", 2) { Upbringing = new(5, 2, 4) });
        Characters("The leanings go from -100 to 100.", new("bob", 1) { Leanings = Of(("calm", 101)) });
        Characters("The likings go from -100 to 100.", new("bob", 1) { Likings = Of(("calm", -101)) });
        Characters("Up to 32 leanings are allowed.", new("bob", 1) { Leanings = Enumerable.Range(0, 33).ToDictionary(i => $"l{i}", _ => 1) });
        Characters("Invalid character.", new("bob", 1) { Parents = ["bob"] });
        Characters("Set the character of parent 'dan' first.", new("bob", 1) { Parents = ["dan"] });
        Characters("Unknown, departed, in-transit or retired actor.", new("cid", 1));
        foreach (var bad in new Upbringing[] { new(-1, 1, 1), new(1, 0, 1), new(1, 101, 1), new(1, 1, 0) }) Characters("Invalid upbringing.", new("bob", 1) { Upbringing = bad });

        void Homes(string expected, HomeReport h) => Refused(expected, () => game.ReportHome(h));
        Homes("Conflicting home revision.", home with { SiteId = "hub" });
        Homes("Expected the next home revision.", home with { Revision = 3 });
        Homes("Home report tick must match the behavior clock.", home with { Revision = 2, Tick = 1 });
        Homes("Unknown or retired site.", home with { Revision = 2, SiteId = "moon" });
        Homes("Unknown or retired site.", home with { Revision = 2, SiteId = "ruin" });
        Homes("Up to 16 different kinds are allowed.", home with { Revision = 2, Kinds = ["damp", "damp"] });

        void Asks(string expected, PlaceQuery q) => Refused(expected, () => game.ChoosePlace(q));
        Asks("Urgency goes from 0 to 100.", new("ada", "r", 101));
        Asks("Urgency goes from 0 to 100.", new("ada", "r", -1));
        Asks("Name sites or options, not both.", new("ada", "r") { SiteIds = ["east"], Options = [] });
        Asks("Each option needs its own ID.", new("ada", "r") { Options = [new("a"), new("a")] });
        Asks("Up to 256 options are allowed.", new("ada", "r") { Options = [.. Enumerable.Range(0, 257).Select(i => new PlaceOption($"o{i}"))] });
        Asks("Invalid ticks.", new("ada", "r") { Options = [new("a") { Ticks = -1 }] });
        Asks("Invalid ticks.", new("ada", "r") { Options = [new("a") { Ticks = 1_000_001 }] });
        Asks("The attributes go from -1000000 to 1000000.", new("ada", "r") { Options = [new("a") { Attributes = Of(("x", 1_000_001)) }] });
        Asks("Unknown, departed, in-transit or retired actor.", new("cid", "r"));
        game.BindActor(new("cid", "cid", "worker"));
        Asks("Only an enrolled actor knows sites. Name the options.", new("cid", "r"));
        string bound = Capture();

        void Maps(string expected, string kind, string site, string? other, int? value) => Refused(expected, () => game.ReviseHabitat(new(town.Map + 1, kind, site, other) { Value = value }));
        Maps("Missing site attribute.", "unmeasure", "east", "loud", null);
        Maps("", "measure", "east", "quiet", null);
        Maps("", "measure", "east", null, 5);
        Maps("The attributes go from -1000000 to 1000000.", "measure", "east", "quiet", 1_000_001);
        Maps("The attributes go from -1000000 to 1000000.", "measure", "east", "quiet", -1_000_001);
        Maps("", "tag", "east", "quiet", 5);
        Maps("", "measure", "moon", "quiet", 5);
        Require(Capture() == bound && before != bound, "A refused call changed the world.");
        // A person has room for 64 likings, whether they come from the parents or from where somebody lived.
        Dictionary<string, int> Kinds(string name, int count) => Enumerable.Range(0, count).ToDictionary(i => $"{name}{i}", _ => 1);
        foreach (string who in new[] { "mum", "dad", "son" }) game.BindActor(new(who, who, "worker"));
        game.SetCharacter(new("mum", 1) { Likings = Kinds("m", 40) });
        game.SetCharacter(new("dad", 1) { Likings = Kinds("d", 40) });
        Characters("The limit 'likings' of actor 'son' is reached: 64.", new("son", 1) { Parents = ["mum", "dad"] });
        game.SetCharacter(new("son", 1) { Parents = ["mum"], Likings = Kinds("d", 23), Upbringing = new(5, 2, 3) });
        game.ReportHome(new("son", 1, 0, null, ["damp"]));
        Homes("The limit 'likings' of actor 'son' is reached: 64.", new("son", 2, 0, null, ["open"]));
        Require(game.ReportHome(new("son", 2, 0, null, ["damp", "m1"])), "Kinds that they know already take no room.");
        // A full site still takes new numbers for what it has.
        for (int i = 1; i < 32; i++) town.Change("measure", "east", $"q{i}", i);
        Maps("", "measure", "east", "q32", 1);
        town.Change("measure", "east", "q31", 7);
        // Repeating a later revision of a character is fine too.
        Character later = new("ada", 2) { Leanings = Of(("calm", 7)) };
        Require(game.SetCharacter(later) && !game.SetCharacter(later) && !game.SetCharacter(later with { Upbringing = ada.Upbringing }), "Repeating the second revision is a conflict.");
        Require(game.CharacterStatus(new("ada")) is { Revision: 2, Home.SiteId: "east" } view && Text(view.Leanings) == Text(Of(("calm", 7))) && view.Likings["wooded"] == 1, "Changing leanings lost something else.");
        Require(ModuleCatalog.Describe().Single(m => m.Id == "behavior").PlaceChoiceVersion == 1, "Hosts can't tell that the engine has this.");
    }

    /// <summary>The same save gives the same answers, and an edited one is refused.</summary>
    private static void CheckSaves(string directory, string? encoding)
    {
        using var town = new Town(directory, "saved", ["east", "west"], encoding, encoding == "br2" ? 2 : null, ["ada", "bob"]);
        var game = town.Game;
        for (int i = 0; i < 6; i++) town.Change("measure", i % 2 == 0 ? "east" : "west", $"a{i / 2}", 10 * i - 20);
        town.Change("unmeasure", "west", "a2");
        town.Change("tag", "west", "damp");
        game.DefineRubric(new("r", 1) { Limits = [new("a0", -100, 100), new("a1", -100)], Weights = [new("a0", 3) { Leanings = Of(("bold", 50), ("calm", -150)) }, new("a1", 2)], Kinds = 40, Peers = 5, Chance = 9, Distance = -2, Enough = new(5, 90, 1, 9) { Patience = "calm" } });
        game.SetCharacter(new("ada", 1) { Leanings = Of(("bold", 20), ("calm", 60)), Likings = Of(("damp", 30), ("wooded", -10)), Upbringing = new(5, 3, 7) });
        game.SetCharacter(new("bob", 1) { Parents = ["ada"], Upbringing = new(50, 3, 7) });
        game.ReportHome(new("ada", 1, 0, "west", ["damp"]));
        // Cid has moved once, after the formative time. That's the most that anybody can have lived so far.
        game.BindActor(new("cid", "cid", "worker"));
        game.SetCharacter(new("cid", 1) { Upbringing = new(5, 3, 7) });
        game.ReportHome(new("cid", 1, 0, "west"));
        town.Advance(9);
        game.ReportHome(new("cid", 2, town.Now, "east"));
        game.ReportHome(new("bob", 1, town.Now, "east", ["open", "wooded"]));
        town.Advance(3);
        string Answers() => Text(new[] { "ada", "bob" }.Select(w => new { Choice = town.Game.ChoosePlace(new(w, "r") { Explain = true }), Character = town.Game.CharacterStatus(new(w)) }));
        string before = Answers();
        Require(before.Contains("\"a0\"", StringComparison.Ordinal) && before.Contains("\"chance\"", StringComparison.Ordinal), $"Setup: {before}.");
        town.Reopen();
        Require(Answers() == before, $"Reopening changed the answers from {before} to {Answers()}.");
        town.Game.Save();
        string once = SaveEdits.Read(town.Slot)["behavior"]!.ToJsonString();
        town.Reopen();
        town.Game.Save();
        Require(SaveEdits.Read(town.Slot)["behavior"]!.ToJsonString() == once, "Reopening changed the save.");

        static JsonObject Choice(JsonObject x) => x["behavior"]!["placeChoice"]!.AsObject();
        static JsonNode Setup(JsonObject x) => x["behavior"]!["autonomy"]!["setup"]!["sites"]!.AsArray().First(s => (string?)s!["siteId"] == "east")!;
        static JsonObject Ada(JsonObject x) => Choice(x)["characters"]![0]!.AsObject();
        static JsonObject Of1(JsonObject x) => Choice(x)["rubrics"]![0]!.AsObject();
        void Edit(Action<JsonObject> edit) => town.Edited("Invalid behavior checkpoint.", edit);
        Edit(x => Choice(x)["rubrics"] = new JsonArray());
        Edit(x => Choice(x)["characters"] = new JsonArray());
        Edit(x => x["behavior"]!["placeChoice"] = new JsonObject());
        Edit(x => Choice(x)["rubrics"]!.AsArray().Add(Of1(x).DeepClone()));
        Edit(x => Choice(x)["characters"]!.AsArray().Add(Ada(x).DeepClone()));
        Edit(x => Of1(x)["version"] = 0);
        Edit(x => Of1(x)["chance"] = -1);
        Edit(x => Of1(x)["limits"]!.AsArray().Add(new JsonObject { ["attribute"] = "a0", ["min"] = 1 }));
        Edit(x => { var limits = Of1(x)["limits"]!.AsArray(); var first = limits[0]!.DeepClone(); limits.RemoveAt(0); limits.Add(first); });
        Edit(x => Ada(x)["given"]!["revision"] = 2);
        Edit(x => Ada(x)["given"]!["actorId"] = "nobody");
        Edit(x => Ada(x)["given"]!["leanings"]!["calm"] = 101);
        Edit(x => Ada(x)["given"]!["leanings"] = new JsonObject { ["calm"] = 60, ["bold"] = 20 });
        Edit(x => Ada(x)["given"]!["upbringing"]!["settle"] = 0);
        Edit(x => Ada(x)["start"]!["damp"] = 101);
        Edit(x => Ada(x)["lived"] = -1);
        // Bob's home is from tick 9 on, so he can't have more than 9 formative ticks behind him, each counted three times.
        Edit(x => Choice(x)["characters"]![1]!["lived"] = 28);
        SaveEdits.Open(Manifest(encoding, encoding == "br2" ? 2 : null), town.Slot, x => Choice(x)["characters"]![1]!["lived"] = 27);
        Edit(x => Ada(x)["lived"] = 1);
        Require((long?)Choice(SaveEdits.Read(town.Slot))["characters"]![2]!["lived"] == 5 * 3 + 4, "Setup: Cid has lived for 19 counted ticks.");
        Edit(x => Choice(x)["characters"]![2]!["lived"] = 20);
        Edit(x => Choice(x)["characters"]![2]!["lived"] = -1);
        Edit(x => { for (int i = 0; i < 256; i++) { var more = Of1(x).DeepClone(); more["rubricId"] = $"r{i:000}"; Choice(x)["rubrics"]!.AsArray().Add(more); } });
        Edit(x => { for (int i = 0; i < 63; i++) Ada(x)["livedIn"]![$"k{i:00}"] = 0; });
        Edit(x => Ada(x).Remove("lived"));
        Edit(x => Ada(x).Remove("home"));
        Edit(x => Ada(x).Remove("livedIn"));
        Edit(x => { foreach (string gone in new[] { "home", "livedIn" }) Ada(x).Remove(gone); });
        Edit(x => { var ghost = Ada(x).DeepClone(); ghost["given"]!["actorId"] = "zed"; ghost["home"]!["actorId"] = "zed"; Choice(x)["characters"]!.AsArray().Add(ghost); });
        Edit(x => Setup(x)["attributes"] = new JsonObject { ["y"] = 2, ["x"] = 1 });
        Edit(x => Setup(x)["attributes"] = new JsonObject());
        Edit(x => Ada(x)["livedIn"]!["damp"] = -1);
        Edit(x => Ada(x)["livedIn"]!["damp"] = 1);
        Edit(x => Ada(x)["home"]!["tick"] = 99);
        Edit(x => Ada(x)["home"]!["siteId"] = "moon");
        Edit(x => Ada(x)["home"]!["actorId"] = "bob");
        Edit(x => Ada(x)["home"]!["revision"] = 0);
        static JsonObject Seen(JsonObject x, string site) => x["behavior"]!["autonomy"]!["minds"]!.AsArray().SelectMany(m => m!["sightings"]!.AsArray()).First(s => (string?)s!["siteId"] == site)!.AsObject();
        Edit(x => Seen(x, "east")["attributes"] = new JsonObject());
        Edit(x => Seen(x, "east")["attributes"]!["a0"] = 1_000_001);
        Edit(x => Seen(x, "east")["attributes"] = new JsonObject { ["b"] = 1, ["a"] = 1 });
        if (encoding != "br2") return;
        var folded = (JsonObject x) => x["behavior"]!["autonomy"]!["foldedMap"]!["sites"]!.AsArray().First(s => (string?)s!["siteId"] == "east")!;
        Edit(x => folded(x)["attributes"] = new JsonObject());
        Edit(x => folded(x)["attributes"]!["a0"] = -1_000_001);
    }

    /// <summary>What the host does with its own lists later changes nothing in the world.</summary>
    private static void CheckCopies(string directory)
    {
        var mine = Of(("nice", 5));
        using var game = EngineSession.Connect(Manifest(), Path.Combine(directory, "choice-copies.sim"));
        game.DefineNeed(new("food", 100, 1));
        game.SetupAutonomy(new([new("hub", [], []) { Attributes = mine }]));
        game.BindActor(new("ada", "ada", "worker"));
        game.AddNeed(new("ada", "food", 10));
        game.EnrollActor(new("ada", "hub", 80));
        game.DefineRubric(new("any", 1) { Weights = [new("nice", 1)] });
        long Score() => game.ChoosePlace(new("ada", "any")).Score!.Value;
        Require(Score() == 5, "Setup.");
        mine["nice"] = 50;
        Require(Score() == 5, "The host's own list is still part of the world.");
        game.AdvanceAutonomy(new(1, 8, 1));
        game.ReadAutonomy(new("ada")).Actor!.Sightings[0].Attributes!["nice"] = 70;
        Require(Score() == 5, "What the host reads is still part of the world.");
        var many = game.ReadAutonomyStatuses(new(["ada"], IncludeSightings: true)).Actors[0].Sightings![0].Attributes!;
        Require(many["nice"] == 5, "Setup.");
        many["nice"] = 70;
        many["zzz"] = 9_999_999;
        Require(Score() == 5, "What the host reads for several people is still part of the world.");
        string[] kinds = ["damp"];
        game.BeginDeltaFeed();
        game.SetCharacter(new("ada", 1) { Upbringing = new(5, 1, 1) });
        game.ReportHome(new("ada", 1, 1, "hub", kinds));
        kinds[0] = "dry";
        game.CharacterStatus(new("ada")).Home!.Kinds![0] = "dry";
        Require(game.CharacterStatus(new("ada")).Home!.Kinds is ["damp"], "What the host reads about a home is still part of the world.");
        // Who somebody is stays private.
        Require(!game.PollDeltas(new(0, 256)).Entries.Any(d => d.Kind == "setCharacter"), "Everybody can read who Ada is.");
    }

    /// <summary>A world that uses none of this saves nothing of it.</summary>
    private static void CheckUnused(string directory)
    {
        using var town = new Town(directory, "unused", ["east"]);
        town.Advance(5);
        town.Game.Save();
        string save = SaveEdits.Read(town.Slot).ToJsonString();
        foreach (string word in new[] { "placeChoice", "attributes", "rubric", "\"value\"" })
            Require(!save.Contains(word, StringComparison.OrdinalIgnoreCase), $"A world that doesn't use it saves '{word}'.");
    }
}
