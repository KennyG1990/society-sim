#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>
/// Whoever looks for something on a map that they can't remember as a whole doesn't walk the same round for good (#559). They go where they haven't been for longest, for the way it takes.
/// </summary>
internal static class SameRoundContract
{
    private const string Who = "ann";
    private static readonly HostManifest World = new(1, "round", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]);
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Check(string directory)
    {
        Around(Path.Combine(directory, "ring.sim"));
        Parallel.For(0, 8, new() { MaxDegreeOfParallelism = 4 }, seed =>
        {
            foreach (int places in new[] { 12, 40, 90 }) foreach (int retention in new[] { 3, 20, 40, 100 }) AnyMap(seed, places, retention);
        });
        AsBefore(Path.Combine(directory, "small.sim"));
        ALongLine(Path.Combine(directory, "line.sim"));
        CalledBack();
        Refused();
        NotWorthTheWay();
        AroundTheStorm();
        ThroughTheFire();
        AndBackAgain();
        BackForWhat();
        ShopNextDoor();
        NearOnesMoreOften();
        FromNearer();
        ThirstyLater(Path.Combine(directory, "thirsty.sim"));
        NothingElseToDo();
        TheySayItsEmpty();
        ALittleIsNotEnough();
        FoundABit();
        ABowlInEveryVillage();
        TurnsBackToABowl();
        ShutStall();
        StillThere();
        EnoughNowAndThen();
        AtAnEmptyStall();
        AtAClosedInn();
        WatchesMore();
        Buried();
        BrokenSaves(Path.Combine(directory, "broken.sim"));
        Console.WriteLine("PASS: #559 nobody walks the same round for good while there's a place where they haven't been for longer");
    }

    /// <summary>One thirsty person, and a well somewhere. Roads are "a-b:3" in both directions or "a>b:3" in one.</summary>
    private static EngineSession Map(string? slot, string roads, string well, int retention, string start, HostManifest? world = null)
    {
        var game = EngineSession.Connect(world ?? World, slot);
        game.DefineNeed(new("water", 100, 1)); game.DefineResource(new("water", 1_000_000)); game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)])); game.SupplyTarget(new("well", "water", 900_000, 1));
        var ways = roads.Split(' ').SelectMany(r => { string[] p = r.Split('-', '>', ':'); return r.Contains('>') ? new[] { (From: p[0], To: p[1], Ticks: int.Parse(p[2])) } : [(p[0], p[1], int.Parse(p[2])), (p[1], p[0], int.Parse(p[2]))]; }).ToArray();
        game.SetupAutonomy(new([.. ways.SelectMany(w => new[] { w.From, w.To }).Distinct().Order(StringComparer.Ordinal).Select(p => new Site(p, [.. ways.Where(w => w.From == p).Select(w => w.To)], p == well ? ["well"] : []))], Retention: retention));
        int revision = 0;
        foreach (var w in ways.Where(w => w.Ticks > 1)) game.ReviseHabitat(new(++revision, "connect", w.From, w.To, w.Ticks));
        game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "water", 40)); game.EnrollActor(new(Who, start));
        return game;
    }

    private static Mind Ann(EngineSession game) => game.ReadAutonomy(new(Who)).Actor!;

    private static LifeEvent[] To(EngineSession game, long until)
    {
        var log = new List<LifeEvent>();
        for (var now = game.ReadAutonomy(new()); now.Tick < until; now = game.ReadAutonomy(new())) log.AddRange(game.AdvanceAutonomy(new(until, 512, now.Batch + 1)).Events);
        return [.. log];
    }

    private static string Walk(IEnumerable<LifeEvent> log) => string.Join(" ", log.Where(e => e.Kind is "arrived" or "act").Select(e => e.Kind == "act" ? $"{e.Tick}:{e.Step!.ActionId}" : $"{e.Tick}>{e.SiteId}"));

    // Six places in a ring, and they remember four ticks. The next one is always one tick away and forgotten. The well is three ticks away from the first.
    private static void Around(string slot)
    {
        const string Ring = "a-b:1 b-c:1 c-d:1 d-e:1 e-f:1 f-a:1 a-well:3";
        using var game = Map(null, Ring, "well", 4, "b");
        var log = To(game, 400);
        long first = log.FirstOrDefault(e => e.Kind == "act")?.Tick ?? -1;
        Require(first is > 6 and < 60, $"They go around a few times, and then to the well: {Walk(log)}");
        Require(log.TakeWhile(e => e.Kind != "act").Count(e => e.Kind == "arrived" && e.SiteId == "a") > 1, $"Setup: they pass the way to the well at least once: {Walk(log)}");
        // The same with each kind of save, opened again in every tick.
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            var world = World with { CheckpointEncoding = encoding };
            var saved = Map(slot + encoding, Ring, "well", 4, "b", world);
            var again = new List<LifeEvent>();
            for (long tick = 1; tick <= 400; tick++) { again.AddRange(To(saved, tick)); saved.Save(); saved.Dispose(); saved = EngineSession.Connect(world, slot + encoding); }
            Require(Walk(again) == Walk(log) && JsonSerializer.Serialize(Ann(saved)) == JsonSerializer.Serialize(Ann(game)), $"{encoding}: the save has all of it.");
            saved.Dispose();
        }
    }

    // Any map, with roads of up to four ticks and some that only go one way. They find the well, and don't walk to and fro between two places.
    private static void AnyMap(int seed, int places, int retention)
    {
        var random = new Random(seed * 1_000 + places);
        // Names say nothing about where a place is.
        string[] names = [.. Enumerable.Range(0, places).Select(i => $"p{i:D2}").OrderBy(_ => random.Next())];
        var roads = new List<string>();
        for (int i = 1; i < places; i++) roads.Add($"{names[random.Next(Math.Max(0, i - 6), i)]}-{names[i]}:{random.Next(1, 5)}");
        for (int i = 0; i < places / 4; i++)
        {
            int from = random.Next(places), to = random.Next(places);
            if (from != to && !roads.Any(r => r.StartsWith($"{names[from]}-{names[to]}:") || r.StartsWith($"{names[to]}-{names[from]}:") || r.StartsWith($"{names[from]}>{names[to]}:"))) roads.Add($"{names[from]}>{names[to]}:{random.Next(1, 5)}");
        }
        using var game = Map(null, string.Join(" ", roads), names[random.Next(places / 2, places)], retention, names[0]);
        var log = To(game, 2_000);
        string where = $"Map {seed} with {places} places, retention {retention}";
        Require(log.Any(e => e.Kind == "act"), $"{where}: they never find the well.");
        // Without having done anything in between.
        var walk = new List<string>();
        int turns = 0;
        foreach (var e in log)
        {
            if (e.Kind == "act") walk.Clear();
            if (e.Kind != "arrived") continue;
            walk.Add(e.SiteId!);
            turns = walk.Count > 2 && walk[^1] == walk[^3] ? turns + 1 : 0;
            Require(turns < 5, $"{where}: they walk to and fro. {string.Join(" ", walk.TakeLast(12))}");
        }
    }

    // They can remember all of it, so nothing is any different: always the nearest one, and nothing more in the save.
    private static void AsBefore(string slot)
    {
        using var game = Map(slot, "home-c:1 home-b:2 home-a:3 c-far:9", "far", 100, "home");
        Require(Walk(To(game, 40)) is var walk && walk.StartsWith("1>c 2>home 4>b 6>home 9>a 12>home 13>c 22>far 22:drink"), $"The nearest one first: {walk}");
        game.Save();
        Require(Ann(game).Lookout == null && !File.ReadAllText(slot).Contains("lookout"), "She has drunk, so she isn't looking any more, and nothing about it is in the save.");
    }

    // 300 places in a row, and they forget each at once. They keep the last 256 where they've looked.
    private static void ALongLine(string slot)
    {
        using var game = Map(slot, string.Join(" ", Enumerable.Range(0, 299).Select(i => $"p{i:D3}-p{i + 1:D3}:1")), "p299", 1, "p000");
        To(game, 200);
        int at = int.Parse(Ann(game).Place[1..]);
        string P(int i) => $"p{i:D3}";
        Require(at == 200 && Ann(game).Lookout is { Needs: [{ NeedId: "water", Level: 0, Since: 0 }], Way: 1 } some && some.Toward == P(201) && some.Places.SequenceEqual(Enumerable.Range(0, 201).Select(i => new SeenPlace(P(i), i))),
            $"{at} places: {JsonSerializer.Serialize(Ann(game).Lookout)}");
        To(game, 290);
        at = int.Parse(Ann(game).Place[1..]);
        Require(at == 290 && Ann(game).Lookout!.Places.SequenceEqual(Enumerable.Range(35, 256).Select(i => new SeenPlace(P(i), i))), $"The last 256 up to {at}: {JsonSerializer.Serialize(Ann(game).Lookout)}");
        // What a game gets to see is a copy. Writing into it changes nothing.
        string before = JsonSerializer.Serialize(Ann(game));
        Array.Fill(Ann(game).Lookout!.Places, new("p000", 9));
        Ann(game).Lookout!.Needs[0] = new("none", 1, 1);
        Require(JsonSerializer.Serialize(Ann(game)) == before, "The game has changed where she has looked.");
    }

    /// <summary>A map with more than one need. What each place has is "place=thing", and there isn't enough of anything until it's filled up.</summary>
    private static EngineSession Town(string roads, string things, int retention, Action<EngineSession> needs, string execution = "sim", HostManifest? world = null, string? slot = null)
    {
        var game = EngineSession.Connect(world ?? World, slot);
        var at = things.Split(' ').Select(t => t.Split('=')).ToArray();
        foreach (string thing in at.Select(t => t[1]).Distinct())
        {
            game.DefineResource(new(thing, 1_000_000));
            game.SupplyTarget(new(thing, thing, 1, 1));
        }
        needs(game);
        (string From, string To, int Ticks)[] ways = [.. roads.Split(' ').Select(r => r.Split('-', '>', ':')).SelectMany(p => new[] { (p[0], p[1], int.Parse(p[2])), (p[1], p[0], int.Parse(p[2])) }).Where(w => !roads.Contains($"{w.Item2}>{w.Item1}:"))];
        game.SetupAutonomy(new([.. ways.Select(w => w.From).Distinct().Order(StringComparer.Ordinal).Select(p => new Site(p, [.. ways.Where(w => w.From == p).Select(w => w.To)], [.. at.Where(t => t[0] == p).Select(t => t[1])]))], Execution: execution, Retention: retention));
        int revision = 0;
        foreach (var w in ways.Where(w => w.Ticks > 1)) game.ReviseHabitat(new(++revision, "connect", w.From, w.To, w.Ticks));
        game.BindActor(new(Who, Who, "person", Capabilities: ["witness"]));
        return game;
    }

    private static void Fill(EngineSession game, string thing) => game.SupplyTarget(new(thing, thing, 900_000, 2));
    private static long Did(IEnumerable<LifeEvent> log, string action) => log.FirstOrDefault(e => e.Kind == "act" && e.Step!.ActionId == action)?.Tick ?? long.MaxValue;

    // The well is at home, and thirst calls them back before they get to the end of a long road. There's always a place on that road they've never seen. Bread turns up next door.
    private static void CalledBack()
    {
        foreach (int retention in new[] { 30, 100 })
        {
            string roads = string.Join(" ", Enumerable.Range(1, 6).Select(i => $"home-n{i}:1")) + " home-p01:1 " + string.Join(" ", Enumerable.Range(1, 40).Select(i => $"p{i:D2}-p{i + 1:D2}:1"));
            using var game = Town(roads, "home=water n4=bread", retention, g =>
            {
                g.DefineNeed(new("water", 100, 3, 3)); g.DefineNeed(new("food", 100, 1));
                g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)]));
            });
            Fill(game, "water");
            game.AddNeed(new(Who, "water", 100)); game.AddNeed(new(Who, "food", 60)); game.EnrollActor(new(Who, "home"));
            for (long tick = 1; tick <= 200; tick++)
            {
                To(game, tick);
                Require(Ann(game) is not { Step.Purpose: "seek" or "act", Lookout.Toward: { } }, $"On the way home she isn't on her way to {Ann(game).Lookout?.Toward} any more.");
            }
            To(game, 2_000);
            Fill(game, "bread");
            Require(Did(To(game, 2_600), "eat") < 2_300, $"Retention {retention}: she finds the bread next door.");
        }
    }

    // The game never lets them through to one place. They try it again now and then, but it doesn't keep them from looking elsewhere.
    private static void Refused()
    {
        using var game = Town("home-locked:1 home-a:1 a-b:1 b-c:1 c-d:1 d-e:1", "e=water", 2, g => { g.DefineNeed(new("water", 100, 1)); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); }, "host");
        game.AddNeed(new(Who, "water", 40)); game.EnrollActor(new(Who, "home"));
        int refused = 0;
        long drunk = -1;
        bool filled = false;
        while (game.ReadAutonomy(new()) is var now && now.Tick < 900 && drunk < 0)
        {
            if (!filled && now.Tick >= 500) { Fill(game, "water"); filled = true; }
            if (Ann(game) is { Waiting: true, Step: { } step })
            {
                bool may = step.Destination != "locked";
                if (!may) refused++;
                game.RespondAutonomy(new(Who, step.Token, may));
                if (step.ActionId == "drink") drunk = now.Tick;
            }
            else game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1));
        }
        Require(drunk is >= 500 and < 700 && refused is > 1 and < 60, $"She drinks at {drunk}, after {refused} refusals.");
    }

    // They have something small to do at home. A place they've never seen is too far for what they'd look for, but that doesn't keep them from the near ones.
    private static void NotWorthTheWay()
    {
        // At 130 it would be worth it if they had nothing else to do, at 500 it wouldn't.
        foreach (int far in new[] { 130, 500 })
        {
            using var game = Town($"home-a:1 home-b:1 home-far:{far}", "home=songs b=bread", 20, g =>
            {
                g.DefineNeed(new("food", 20, 0)); g.DefineNeed(new("calm", 20, 1));
                g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 20)])); g.DefineAction(new("sing", 1, "songs", 2, 1, [new("calm", 1)]));
            });
            Fill(game, "songs");
            game.AddNeed(new(Who, "food", 8)); game.AddNeed(new(Who, "calm", 10)); game.EnrollActor(new(Who, "home"));
            var before = To(game, 1_000);
            Fill(game, "bread");
            Require(before.All(e => e.SiteId != "far") && Did(before, "sing") < 100 && Did(To(game, 1_200), "eat") < 1_100, $"She finds the bread, and doesn't go {far} ticks for it.");
        }
    }

    // One place is behind a storm, and another one is a bit farther without any danger. That's where they go, also when they've already looked for a while.
    private static void AroundTheStorm()
    {
        using var game = Town("home-a:1 home-storm:1 storm-behind:1 home-safe:6", "behind=water", 3, g => { g.DefineNeed(new("water", 100, 1)); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); });
        game.AddNeed(new(Who, "water", 40)); game.EnrollActor(new(Who, "home"));
        To(game, 1);
        game.ReportHazard(new("storm", "site", 15, "storm", 1, 5_000, 1, "sky", ["storm"], true));
        var log = To(game, 40);
        Require(log.First(e => e.Kind == "arrived" && e.SiteId is "storm" or "behind" or "safe").SiteId == "safe", $"The safe one first: {Walk(log)}");
        // She has been to both long ago, and longer ago to c for the way it takes. With a storm on the way, the 10 ticks to b are as much as 25, and then it's c's turn.
        foreach (bool storm in new[] { false, true })
        {
            using var later = Town("home-c:30 z-b:9", "home=songs b=water", 100, g =>
            {
                g.DefineNeed(new("water", 100, 1)); g.DefineNeed(new("calm", 200, 1));
                g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); g.DefineAction(new("sing", 1, "songs", 2, 1, [new("calm", 200)]));
            }, "host");
            Fill(later, "songs");
            later.AddNeed(new(Who, "water", 40)); later.EnrollActor(new(Who, "home"));
            var walk = new List<string>();
            for (var now = later.ReadAutonomy(new()); now.Tick < 215; now = later.ReadAutonomy(new()))
            {
                // The road to z is only built after she has been to c. Later she feels like singing, and does it until she has forgotten both.
                if (now.Tick == 95 && later.ReadBehavior(new(Who)).Levels!.Length == 1) later.AddNeed(new(Who, "calm", 105));
                if (now.Tick == 60 && walk.Count == 2) { later.ReviseHabitat(new(5, "connect", "home", "z", 1)); later.ReviseHabitat(new(6, "connect", "z", "home", 1)); walk.Add("road"); }
                if (storm && now.Tick == 100 && !walk.Contains("storm")) { later.ReportHazard(new("storm", "site", 15, "storm", 100, 5_000, 1, "sky", ["z"], true)); walk.Add("storm"); }
                if (Ann(later) is { Waiting: true, Step: { } step } && (step.ActionId == null || now.Tick >= 172)) { later.RespondAutonomy(new(Who, step.Token, true)); walk.Add(step.ActionId ?? step.Destination); }
                else later.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1));
            }
            Require(string.Join(" ", walk).StartsWith(storm ? "c home road z b z home storm sing c" : "c home road z b z home sing z b z home"), $"With a storm: {storm}. {string.Join(" ", walk)}");
        }
    }

    // The only way to the bakery leads through a fire. She has never been there, but she has nothing left, so finding something is worth 10,000 to her, less the way.
    // There's bread at home, a fire at the gate, and a dead end behind it. She looks for something that isn't there, or for the place where she has promised to be. If the bread isn't worth the way back through the
    // fire to her, she doesn't go in. Otherwise she'd starve behind it, a few ticks away from bread that she knows.
    private static void AndBackAgain()
    {
        foreach (bool job in new[] { false, true })
            // What has often worked is worth more to her. For the strongest fire that takes many meals. As long as she has some fun, she doesn't eat as often.
            foreach (var (severity, meal, goes) in new[] { (20, 30, true), (30, 30, true), (40, 30, true), (49, 30, !job), (40, 10, false), (2, 1, false) })
            {
                using var game = Town("home-gate:2 gate-back:2", "home=bread", 5_000, g =>
                {
                    g.DefineNeed(new("food", 100, 1)); g.DefineNeed(new("fun", 100, 0)); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", meal)]));
                    g.DefineResource(new("toy", 1)); g.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 50)]));
                });
                Fill(game, "bread");
                game.AddNeed(new(Who, "food", 90)); game.AddNeed(new(Who, "fun", job ? 100 : 0)); game.EnrollActor(new(Who, "home"));
                if (job) Require(game.SetCommitment(new(Who, "show", "guild", 1, "play", 0, 2_000, 100)), "Setup: a promise.");
                game.ReportHazard(new("fire", "site", severity, "fire", 0, 5_000, 1, "watch", ["gate"]));
                int hungry = 0;
                var log = new List<LifeEvent>();
                for (long tick = 1; tick <= 600; tick++) { log.AddRange(To(game, tick)); if (game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "food").Level == 0) hungry++; }
                Require(log.Any(e => e.Kind == "arrived" && e.SiteId == "back") == goes && (hungry < 40 || meal == 1), $"A fire of {severity}, a meal of {meal}, a promise: {job}. {hungry} ticks with nothing to eat. {Walk(log.Where(e => e.Kind == "arrived").Take(20))}");
            }
    }

    // What counts for the way back is the best thing for each need that falls, on this side of the fire, as long as it works.
    private static void BackForWhat()
    {
        foreach (var (what, home, gate, severity, goes) in new[]
        {
            ("water, and bread that's not worth it", "bread10 water", "", 40, false), ("crumbs, and good bread", "bread1 bread30", "", 20, true), ("a song that hardly helps, but calm doesn't fall", "bread30 song", "", 20, true),
            ("bread that's behind the fire as well", "", "bread10", 40, true), ("bread that they never get", "never10", "", 40, true),
        })
        {
            string[] things = [.. $"{home} {gate}".Split(' ', StringSplitOptions.RemoveEmptyEntries)];
            using var game = Town("home-gate:1 gate-back:2", string.Join(" ", things.Select(t => $"{(gate.Contains(t) ? "gate" : "home")}={t}")), 5_000, g =>
            {
                foreach (var (need, falls) in new[] { ("food", 1), ("water", things.Contains("water") ? 1 : 0), ("calm", 0), ("fun", 0) }) g.DefineNeed(new(need, 100, falls));
                foreach (string t in things) g.DefineAction(new("use-" + t, 1, t, 2, 1, [t == "water" ? new("water", 100) : t == "song" ? new("calm", 1) : new("food", int.Parse(t[5..]))]));
                g.DefineResource(new("toy", 1)); g.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 50)]));
            }, "host");
            foreach (string t in things) Fill(game, t);
            foreach (string need in new[] { "food", "water", "calm", "fun" }) game.AddNeed(new(Who, need, need == "food" ? 60 : 100));
            game.EnrollActor(new(Who, gate == "" ? "home" : "gate"));
            var log = new List<LifeEvent>();
            void Until(long end)
            {
                for (var now = game.ReadAutonomy(new()); now.Tick < end; now = game.ReadAutonomy(new()))
                    if (Ann(game) is { Waiting: true, Step: { } step }) log.Add(game.RespondAutonomy(new(Who, step.Token, step.ActionId?.Contains("never") != true)));
                    else game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1));
            }
            // If the bread never works, she looks for food anyway. So there it burns from the start.
            bool never = home.StartsWith("never", StringComparison.Ordinal);
            if (!never) Until(40);
            game.ReportHazard(new("fire", "site", severity, "fire", never ? 0 : 40, 5_000, 1, "watch", ["gate"]));
            Until(60);
            Require(never || Ann(game).Place == "home" && log.All(e => e.SiteId != "back"), $"Setup, {what}: she's at home. {Walk(log)}");
            game.ReportNeedDelta(new("round", "bored", Who, "fun", -100, 60, "guild", "bored"));
            Until(200);
            Require(log.Any(e => e.SiteId == "back") == goes, $"At home: {what}. {Walk(log.Where(e => e.Kind == "arrived").Take(20))}");
        }
    }

    private static void ThroughTheFire()
    {
        foreach (var (severity, bakery, goes) in new[] { (1, "back", true), (30, "back", true), (49, "back", true), (50, "back", false), (100, "back", false), (30, "gate", true) })
        {
            using var game = Town("home-gate:2 home-road:1 gate-back:1", bakery + "=bread", 5, g => { g.DefineNeed(new("food", 100, 1)); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)])); });
            Fill(game, "bread");
            game.AddNeed(new(Who, "food", 0)); game.EnrollActor(new(Who, "home"));
            game.ReportHazard(new("fire", "site", severity, "fire", 0, 5_000, 1, "watch", ["gate"]));
            var log = To(game, 300);
            Require(goes ? Did(log, "eat") < 12 : log.All(e => e.Kind != "arrived" || e.SiteId is "home" or "road"), $"A fire of {severity}: {Walk(log.Take(30))}");
        }
        // In a storm out in the open nobody looks around for food, not even in the weakest.
        using var storm = Town("home-road:1 road-back:1", "back=bread", 5, g => { g.DefineNeed(new("food", 100, 1)); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)])); });
        Fill(storm, "bread"); storm.ReviseHabitat(new(1, "shelter", "home"));
        storm.AddNeed(new(Who, "food", 0)); storm.EnrollActor(new(Who, "home"));
        storm.ReportHazard(new("storm", "global", 1, "rain", 0, 200, 1, "watch"));
        Require(To(storm, 100).All(e => e.Kind != "arrived"), "She stays under her roof.");
        Require(Did(To(storm, 220), "eat") < 210, "And goes when it's over.");
    }

    // A shop next door, a meal every 100 ticks, and villages far away that have nothing. By the time she's hungry again she has forgotten the shop. It's still where she looks first.
    private static void ShopNextDoor()
    {
        using var game = Town("home-shop:1 " + string.Join(" ", Enumerable.Range(0, 10).Select(i => $"home-v{i}:60")), "shop=bread", 20, g => { g.DefineNeed(new("food", 100, 1)); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)])); });
        Fill(game, "bread");
        game.AddNeed(new(Who, "food", 40)); game.EnrollActor(new(Who, "home"));
        var log = To(game, 8_000);
        Require(log.All(e => e.SiteId is "home" or "shop") && log.Count(e => e.Kind == "act") > 60, $"She has {log.Count(e => e.Kind == "act")} meals, and was at {string.Join(", ", log.Select(e => e.SiteId).Distinct())}.");
    }

    // There's nothing anywhere. They look at all three again and again, and at the near one most often.
    private static void NearOnesMoreOften()
    {
        using var game = Town("home-near:1 home-far:10 home-farther:20", "home=water", 1, g => { g.DefineNeed(new("water", 100, 1)); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); });
        game.AddNeed(new(Who, "water", 40)); game.EnrollActor(new(Who, "home"));
        var log = To(game, 3_000);
        int Times(string place) => log.Count(e => e.Kind == "arrived" && e.SiteId == place);
        Require(Walk(log).StartsWith("1>near 2>home 12>far 22>home 42>farther 62>home 63>near ") && Times("farther") > 40 && Times("far") > 40 && Times("near") > 1.9 * Times("far"),
            $"near {Times("near")}, far {Times("far")}, farther {Times("farther")}: {Walk(log.Take(12))}");
    }

    // They set off for the well from x, nine ticks away, and the game stops them at home. Then y would be next. But from home it's only six ticks to the well, so they try again.
    private static void FromNearer()
    {
        using var game = Town("home-gate:2 gate-well:4 gate-y:5 home-x:3", "well=water", 100, g => { g.DefineNeed(new("water", 100, 1)); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); }, "host");
        Fill(game, "water");
        game.AddNeed(new(Who, "water", 40)); game.EnrollActor(new(Who, "gate"));
        var walk = new List<string>();
        while (game.ReadAutonomy(new()) is var now && now.Tick < 80 && !walk.Contains("drink"))
        {
            if (Ann(game) is not { Waiting: true, Step: { } step }) { game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1)); continue; }
            bool stopped = !walk.Contains("stopped") && Ann(game) is { Place: "home", Lookout: { Toward: "well", Way: 9 } };
            game.RespondAutonomy(new(Who, step.Token, !stopped));
            walk.Add(stopped ? "stopped" : step.ActionId ?? step.Destination);
        }
        Require(string.Join(" ", walk) == "home x home stopped gate well drink", $"The well before y: {string.Join(" ", walk)}");
    }

    // They're looking for bread, come past the well and forget it soon. Then they get thirsty. For that they haven't looked anywhere yet, so they start with the nearest place.
    private static void ThirstyLater(string slot)
    {
        string fed = slot + ".fed.sim";
        using (var game = Town("start>home:1 home-m:1 m-a:1 home-b:3", "a=water b=bread", 2, g =>
        {
            g.DefineNeed(new("food", 100, 0)); g.DefineNeed(new("water", 100, 1, 5));
            g.DefineAction(new("eat", 1, "bread", 1_000_000, 1, [new("food", 100)])); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)]));
        }, slot: slot))
        {
            game.AddNeed(new(Who, "food", 10)); game.AddNeed(new(Who, "water", 64)); game.EnrollActor(new(Who, "start", 90));
            // When she comes by for the first time, there isn't enough water yet.
            var log = To(game, 4);
            Fill(game, "water");
            log = [.. log, .. To(game, 6)];
            Require(Ann(game).Lookout is { Needs: [{ NeedId: "food", Since: 0 }, { NeedId: "water", Since: 5 }], Toward: "a" }, $"Setup: she's looking for both. {JsonSerializer.Serialize(Ann(game).Lookout)}");
            game.Save();
            File.Copy(slot, fed);
            log = [.. log, .. To(game, 7)];
            Require(Walk(log) == "1>home 2>m 3>a 4>m 5>home 6>m 7>a 7:drink", $"Back to where she was: {Walk(log)}");
        }
        SaveEdits.Refuse(World, slot, "Invalid search for a need.", save => save["behavior"]!["autonomy"]!["minds"]![0]!["lookout"]!["needs"]![1]!["since"] = 7);
        // Somebody gives her enough to eat, and the well runs dry. After as long as she can remember things it's only about the water, and where she was before that no longer matters.
        using (var game = EngineSession.Connect(World, fed))
        {
            game.ReportNeedDelta(new("round", "gift", Who, "food", 90, 6, "guild", "gift"));
            game.ReconcileTarget(new("round", "water", 0, 1, 6, "guild", "dry"));
            To(game, 8);
            Require(Ann(game).Lookout is { Needs: [{ NeedId: "food", Since: 0, Enough: 7 }, { NeedId: "water", Since: 5 }] } both && both.Places[0].SiteId == "start", $"Setup: she has had enough since 7. {JsonSerializer.Serialize(Ann(game).Lookout)}");
            To(game, 9);
            Require(Ann(game).Lookout is { Needs: [{ NeedId: "water" }] } looks && looks.Places.All(p => p.SiteId != "start"), $"Now it's only the water. {JsonSerializer.Serialize(Ann(game).Lookout)}");
            game.Save();
        }
        EngineSession.Connect(World, fed).Dispose();
    }

    // Every place is farther than what they look for is worth. They have nothing else to do, so they go anyway, and to each of them.
    private static void NothingElseToDo()
    {
        using var game = Town("home-a:150 home-b:160 home-c:170", "c=bread", 100, g => { g.DefineNeed(new("food", 20, 0)); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 20)])); });
        Fill(game, "bread");
        game.AddNeed(new(Who, "food", 8)); game.EnrollActor(new(Who, "home"));
        var log = To(game, 1_000);
        Require(Walk(log) == "150>a 300>home 460>b 620>home 790>c 790:eat 961>home", $"One after the other: {Walk(log)}");
    }

    // Somebody has told them that there's nothing at the inn, but there is. It comes after the places they know nothing about, and then it has its turn like all others.
    private static void TheySayItsEmpty()
    {
        using var game = Town("home-inn:1 home-a:3 home-b:4", "inn=bread", 1, g => { g.DefineNeed(new("food", 100, 1)); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)])); },
            world: new(1, "round", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior", "social"]));
        Fill(game, "bread");
        game.RecordSocial(new("rumor", 0, Who, "see", Subject: "inn", Predicate: "availability", Value: "empty", Until: 10_000));
        game.AddNeed(new(Who, "food", 40)); game.EnrollActor(new(Who, "home"));
        var log = To(game, 40);
        Require(Walk(log).StartsWith("3>a 6>home 10>b 14>home 15>inn 15:eat"), $"The inn is last, but not left out: {Walk(log)}");
    }

    // The ring again, and now and then somebody gives her a sip. She still goes on looking where she hasn't been for longest, and finds the well as she would without it.
    private static void ALittleIsNotEnough()
    {
        using var game = Map(null, "a-b:1 b-c:1 c-d:1 d-e:1 e-f:1 f-a:1 a-well:3", "well", 4, "b");
        var log = new List<LifeEvent>();
        for (long tick = 1; tick <= 400 && log.All(e => e.Kind != "act"); tick++)
        {
            log.AddRange(To(game, tick));
            if (tick % 3 == 0) game.ReportNeedDelta(new("round", $"sip-{tick}", Who, "water", 4, tick, "guild", "a sip"));
        }
        Require(log[^1] is { Kind: "act", Tick: < 60 }, $"A sip doesn't fill her: {Walk(log)}");
    }

    // There's a stall next door that has one bite every now and then. Next time she looks there first, but everything else keeps its turn. So she comes to the bakery as well.
    private static void FoundABit()
    {
        using var game = Town("home-stall:1 " + string.Join(" ", Enumerable.Range(0, 9).Select(i => $"home-v{i}:{i + 3}")), "stall=bites v8=bread", 2, g =>
        {
            g.DefineNeed(new("food", 100, 1));
            g.DefineAction(new("nibble", 1, "bites", 1, 1, [new("food", 15)])); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)]));
        });
        Fill(game, "bread");
        game.AddNeed(new(Who, "food", 30)); game.EnrollActor(new(Who, "home"));
        var log = new List<LifeEvent>();
        int bites = 1;
        for (long tick = 1; tick <= 600 && Did(log, "eat") == long.MaxValue; tick++)
        {
            log.AddRange(To(game, tick));
            if (tick % 20 == 0 && log.Count(e => e.Kind == "act") == bites) { game.SupplyTarget(new("bites", "bites", 1, ++bites)); }
        }
        string[] stops = [.. log.Where(e => e.Kind is "arrived" && e.SiteId != "home").Select(e => e.SiteId!)];
        // She still remembers the stall when she sets off for the first village. After that it's next again, and then come the others.
        Require(Did(log, "nibble") == 1 && Did(log, "eat") < 400 && stops[..4].SequenceEqual(["stall", "v0", "stall", "v1"]), $"She comes to the bakery at {Did(log, "eat")}: {string.Join(" ", stops)}");
    }

    // Eight villages in a ring, each with a small bowl that's full again by the time she comes back. The bakery is a bit farther away. She doesn't stay with the bowls.
    private static void ABowlInEveryVillage()
    {
        string ring = string.Join(" ", Enumerable.Range(0, 8).Select(i => $"v{i}-v{(i + 1) % 8}:15"));
        using var game = Town(ring + " v0-bakery:25", string.Join(" ", Enumerable.Range(0, 8).Select(i => $"v{i}=bowl{i}")) + " bakery=bread", 100, g =>
        {
            g.DefineNeed(new("food", 100, 1)); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)]));
            for (int i = 0; i < 8; i++) g.DefineAction(new($"nibble{i}", 1, $"bowl{i}", 1, 1, [new("food", 10)]));
        });
        Fill(game, "bread");
        game.AddNeed(new(Who, "food", 40)); game.EnrollActor(new(Who, "v0"));
        var log = new List<LifeEvent>();
        for (long tick = 60; tick <= 1_200; tick += 60)
        {
            log.AddRange(To(game, tick));
            for (int i = 0; i < 8; i++) if (game.ReadBehavior(new(TargetId: $"bowl{i}")).Stock is { Units: 0 } empty) game.SupplyTarget(new($"bowl{i}", $"bowl{i}", 1, empty.Revision + 1));
        }
        Require(Did(log, "eat") < 600 && log.Count(e => e.Kind == "act") > 8, $"She comes to the bakery: {Walk(log.Take(80))}");
    }

    // A bowl on the way makes her turn back before she gets to the next one. She still knows that there was one, and whose turn it is. Otherwise she'd only walk from bowl to bowl.
    private static void TurnsBackToABowl()
    {
        foreach (var (roads, villages, retention, opens) in new[] { ("v0-v1:25 v0-v2:25 v2-bakery:8", 3, 40, 1_000), (string.Join(" ", Enumerable.Range(1, 5).Select(i => $"v0-v{i}:15")) + " v5-bakery:8", 6, 100, 1) })
        {
            using var game = Town(roads, string.Join(" ", Enumerable.Range(0, villages).Select(i => $"v{i}=bowl{i}")) + " bakery=bread", retention, g =>
            {
                g.DefineNeed(new("food", 100, 1)); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)]));
                for (int i = 0; i < villages; i++) g.DefineAction(new($"nibble{i}", 1, $"bowl{i}", 1, 1, [new("food", 5)]));
            });
            for (int i = 0; i < villages; i++) game.SupplyTarget(new($"bowl{i}", $"bowl{i}", 1, 2) { RegenUnits = 1, RegenIntervalTicks = 20, RegenCap = 1 });
            game.AddNeed(new(Who, "food", 40)); game.EnrollActor(new(Who, "v0"));
            var log = new List<LifeEvent>(To(game, opens));
            Fill(game, "bread");
            log.AddRange(To(game, opens + 1_000));
            Require(Did(log, "eat") < opens + 700 && log.Count(e => e.Kind == "act") > 8, $"{villages} villages: she comes to the bakery at {Did(log, "eat")}. {Walk(log.TakeLast(60))}");
        }
    }

    // The stall next door always had a bite. Now they don't let her in any more, and later the bakery opens. She doesn't stay at the closed door for good.
    private static void ShutStall()
    {
        foreach (int retention in new[] { 5, 20, 100 })
        {
            using var game = Town("home-stall:1 home-v0:3 home-v1:4 home-v2:5 v2-bakery:6", "stall=bites bakery=bread", retention, g =>
            {
                g.DefineNeed(new("food", 100, 1)); g.DefineAction(new("nibble", 1, "bites", 1, 1, [new("food", 5)])); g.DefineAction(new("eat", 1, "bread", 2, 1, [new("food", 100)]));
            }, "host");
            game.SupplyTarget(new("bites", "bites", 1, 2) { RegenUnits = 1, RegenIntervalTicks = 10, RegenCap = 1 });
            game.AddNeed(new(Who, "food", 40)); game.EnrollActor(new(Who, "home"));
            int bites = 0, refused = 0;
            long ate = 0;
            for (var now = game.ReadAutonomy(new()); now.Tick < 1_000 && ate == 0; now = game.ReadAutonomy(new()))
            {
                if (now.Tick == 300 && game.ReadBehavior(new(TargetId: "bread")).Stock!.Units == 1) Fill(game, "bread");
                if (Ann(game) is not { Waiting: true, Step: { } step }) { game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1)); continue; }
                bool shut = step.Destination == "stall" && step.ActionId == null && now.Tick > 200;
                game.RespondAutonomy(new(Who, step.Token, !shut));
                if (shut) refused++;
                if (step.ActionId == "nibble") bites++;
                if (step.ActionId == "eat") ate = now.Tick;
            }
            Require(bites > 1 && refused > 0 && ate is > 300 and < 600, $"She remembers for {retention}: {bites} bites, {refused} times at the closed door, at the bakery at {ate}.");
        }
    }

    // She stays where she has found something, because she still remembers what's everywhere else. When she leaves, it still counts as found.
    private static void StillThere()
    {
        using var game = Town("stall-road:1", "stall=bites", 12, g => { g.DefineNeed(new("food", 100, 1)); g.DefineAction(new("nibble", 1, "bites", 1, 1, [new("food", 15)])); });
        game.SupplyTarget(new("bites", "bites", 1, 2) { RegenUnits = 1, RegenIntervalTicks = 9, RegenCap = 1 });
        game.AddNeed(new(Who, "food", 20)); game.EnrollActor(new(Who, "stall"));
        int stays = 0;
        for (long tick = 1; tick <= 100; tick++)
        {
            bool ate = To(game, tick).Any(e => e.Kind == "act");
            if (Ann(game).Lookout is not { } looks) continue;
            if (ate) stays = 1;
            else if (stays > 0 && Ann(game) is { Place: "stall", Step: null }) stays++;
            else { Require(stays < 3 || looks.Places.Single(p => p.SiteId == "stall").Found == true, $"She has found something there: {JsonSerializer.Serialize(looks)}"); if (stays > 2) return; stays = 0; }
        }
        Require(false, "Setup: she eats, stays for a while and leaves.");
    }

    // Every now and then she has just enough for a few ticks, but not for as long as she can remember things. So she's still looking, and doesn't start with the near places again.
    private static void EnoughNowAndThen()
    {
        using var game = Town(string.Join(" ", Enumerable.Range(0, 30).Select(i => $"home-v{i}:1")) + " home-far:6", "far=water", 8, g => { g.DefineNeed(new("water", 100, 1)); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); });
        Fill(game, "water");
        game.AddNeed(new(Who, "water", 30)); game.EnrollActor(new(Who, "home"));
        var log = new List<LifeEvent>();
        for (long tick = 1; tick <= 400 && log.All(e => e.Kind != "act"); tick++)
        {
            log.AddRange(To(game, tick));
            if (tick % 20 == 0) game.ReportNeedDelta(new("round", $"cup-{tick}", Who, "water", 78 - game.ReadBehavior(new(Who)).Levels![0].Level, tick, "guild", "a cup"));
        }
        Require(log[^1] is { Kind: "act", Tick: < 120 }, $"She looks at each place once, and then comes the far one: {Walk(log)}");
    }

    // There's a stall in every village, and all of them are empty. On the way to one of them somebody gives her a cup. She hasn't found that there, so she goes on looking where she was.
    private static void AtAnEmptyStall()
    {
        using var game = Town(string.Join(" ", Enumerable.Range(0, 12).Select(i => $"home-v{i}:1")) + " home-far:6", string.Join(" ", Enumerable.Range(0, 12).Select(i => $"v{i}=stall{i}")) + " far=water", 8, g =>
        {
            g.DefineNeed(new("water", 100, 1)); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)]));
            for (int i = 0; i < 12; i++) g.DefineAction(new($"sip{i}", 1, $"stall{i}", 2, 1, [new("water", 100)]));
        });
        Fill(game, "water");
        game.AddNeed(new(Who, "water", 30)); game.EnrollActor(new(Who, "home"));
        var log = new List<LifeEvent>();
        long cup = 0;
        for (long tick = 1; tick <= 400 && log.All(e => e.Kind != "act"); tick++)
        {
            log.AddRange(To(game, tick));
            if (Ann(game) is not { Place: "home", Step: not null } || tick < cup + 12) continue;
            cup = tick;
            game.ReportNeedDelta(new("round", $"cup-{tick}", Who, "water", 78 - game.ReadBehavior(new(Who)).Levels![0].Level, tick, "guild", "a cup"));
        }
        Require(log[^1] is { Kind: "act", Step.ActionId: "drink", Tick: < 60 }, $"She looks at each stall once, and then comes the far one: {Walk(log)}");
    }

    // The same with inns that are closed for the season: she isn't rested because of them.
    private static void AtAClosedInn()
    {
        using var game = Town(string.Join(" ", Enumerable.Range(0, 12).Select(i => $"home-v{i}:1")) + " home-far:6", "far=sofa", 8, g => { g.DefineNeed(new("rest", 100, 1)); g.DefineAction(new("nap", 1, "sofa", 2, 1, [new("rest", 100)])); });
        for (int i = 0; i < 12; i++) game.DefineSustainedActivity(new("inn" + i, 1, "v" + i, 1, 1, 50, [new("rest", 20)], WindowStart: 100_000, WindowEnd: 100_100));
        Fill(game, "sofa");
        game.AddNeed(new(Who, "rest", 30)); game.EnrollActor(new(Who, "home"));
        var log = new List<LifeEvent>();
        long cup = 0;
        for (long tick = 1; tick <= 400 && log.All(e => e.Kind != "act"); tick++)
        {
            log.AddRange(To(game, tick));
            if (Ann(game) is not { Place: "home", Step: not null } || tick < cup + 12) continue;
            cup = tick;
            game.ReportNeedDelta(new("round", $"cup-{tick}", Who, "rest", 78 - game.ReadBehavior(new(Who)).Levels![0].Level, tick, "guild", "a strong tea"));
        }
        Require(log[^1] is { Kind: "act", Step.ActionId: "nap", Tick: < 60 }, $"She looks at each village once, and then comes the far one: {Walk(log)}");
    }

    // She wants more than her threshold, because she would share. That's as good a reason to look, and it doesn't end after a while because she has "enough".
    private static void WatchesMore()
    {
        string roads = string.Join(" ", Enumerable.Range(1, 5).Select(i => $"home-n{i}:1")) + " home-far:9 far-well:1";
        using var game = Town(roads, "well=water", 4, g => { g.DefineNeed(new("water", 100, 0)); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); });
        Fill(game, "water");
        game.AddNeed(new(Who, "water", 60)); game.EnrollActor(new(Who, "home", 50));
        Require(To(game, 40).Length == 0 || Ann(game).Lookout == null, "Setup: she has enough.");
        Require(game.SetHelpPolicy(new(Who, 1, 40, 100_000, "water", 90, 5, "shared", [])), "Setup: she watches more.");
        var log = To(game, 200);
        Require(Did(log, "drink") < 120, $"She finds the well: {Walk(log.Take(60))}");
    }

    // Who has died isn't looking for anything.
    private static void Buried()
    {
        using var game = Town("a-b:1", "b=water", 100, g => { g.DefineNeed(new("water", 100, 1)); g.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)])); });
        game.RecordLifecycle(new("seed", 0, Who, "seed", "adult"));
        game.AddNeed(new(Who, "water", 40)); game.EnrollActor(new(Who, "a"));
        To(game, 9);
        Require(Ann(game) is { Step: null, Lookout: not null }, "Setup: she has looked everywhere, and waits.");
        game.RecordLifecycle(new("end", 9, Who, "death"));
        Require(Ann(game) is { RetiredAt: 9, Lookout: null }, "It's over.");
    }

    private static void BrokenSaves(string slot)
    {
        using (var game = Map(slot, "a-b:1 b-c:1 c-d:1 d-e:1 e-f:1 f-a:1 a-well:3", "well", 4, "b"))
        {
            To(game, 5);
            Require(Ann(game).Lookout is { Toward: not null, Places.Length: > 2 }, "Setup: she's on her way, and has looked at some.");
            game.Save();
        }
        void Broken(Action<JsonObject, JsonArray, JsonArray> edit, string why = "Invalid search for a need.") => SaveEdits.Refuse(World, slot, why, save =>
        {
            var looks = save["behavior"]!["autonomy"]!["minds"]![0]!["lookout"]!.AsObject();
            edit(looks, looks["needs"]!.AsArray(), looks["places"]!.AsArray());
        });
        Broken((_, needs, _) => needs.Clear());
        Broken((_, needs, _) => needs.Add(needs[0]!.DeepClone()));
        Broken((_, needs, _) => needs[0] = null, "A row is empty.");
        Broken((_, needs, _) => needs[0]!["needId"] = "food");
        foreach (int level in new[] { -1, 101 }) Broken((_, needs, _) => needs[0]!["level"] = level);
        foreach (int since in new[] { -1, 1, 6 }) Broken((_, needs, _) => needs[0]!["since"] = since);
        foreach (int enough in new[] { -1, 6 }) Broken((_, needs, _) => needs[0]!["enough"] = enough);
        Broken((looks, _, _) => looks["toward"] = "nowhere");
        Broken((looks, _, _) => looks.Remove("toward"));
        Broken((looks, _, _) => looks.Remove("way"));
        Broken((looks, _, _) => looks["way"] = 0);
        Broken((_, _, places) => places.Clear());
        Broken((_, _, places) => places[0] = null, "A row is empty.");
        Broken((_, _, places) => places[0]!["siteId"] = "nowhere");
        Broken((_, _, places) => places[1]!["siteId"] = (string)places[0]!["siteId"]!);
        Broken((_, _, places) => places[0]!["tick"] = 5);
        Broken((_, _, places) => places[^1]!["tick"] = 6);
        Broken((_, _, places) => places[0]!["from"] = 0);
        Broken((_, _, places) => places[0]!["found"] = false);
        Broken((looks, _, _) => looks["again"] = false);
        foreach (var (field, value) in new (string, JsonNode)[] { ("from", 1), ("found", true) })
            SaveEdits.Open(World, slot, save => save["behavior"]!["autonomy"]!["minds"]![0]!["lookout"]!["places"]![0]![field] = value);
        SaveEdits.Open(World, slot, save => save["behavior"]!["autonomy"]!["minds"]![0]!.AsObject().Remove("lookout"));
    }
}
