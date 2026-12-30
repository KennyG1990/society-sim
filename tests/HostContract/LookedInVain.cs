#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#608: whoever looks in vain for one need expects less of the next place each time, so what they can have right here comes first.</summary>
internal static class LookedInVainContract
{
    private const string Who = "ann";
    private static HostManifest World(string? encoding = null) => new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact", CheckpointEncoding = encoding };

    public static void Check(string directory)
    {
        SmallMeal(Path.Combine(directory, "small.sim"));
        LongRoad();
        WaterAtLast();
        FartherThanHome();
        WellFarAway();
        NotYetHungry();
        AfterSleep();
        TiredAsWell();
        LongWays();
        SoonForgotten();
        OneStall();
        OthersInBetween();
        EachBreakCounts();
        OneOfTwoFound();
        MuchThirstier();
        WhatComesFirst();
        StoppedOnTheWay();
        Crumbs();
        NobodysAgreement();
        OneBiteOnTheWay();
        WhatTheyCameFor();
        CloseBy();
        NotWhatNeverWorked();
        OneUndoesTheOther();
        BeforeTheBedCloses();
        ToTheMeal();
        TheFarWell();
        OnTimeAllTheSame();
        Tireless(Path.Combine(directory, "tireless.sim"));
        BrokenSaves(Path.Combine(directory, "broken.sim"));
        Console.WriteLine("PASS: #608 whoever looks in vain takes what's right here first, and goes on looking afterwards");
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private sealed class Town : IDisposable
    {
        private readonly HostManifest world;
        private readonly string? slot;
        internal EngineSession Game { get; private set; }
        internal List<LifeEvent> Log { get; } = [];
        internal int Hungry { get; private set; }
        internal HashSet<string> Seen { get; } = [];
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Ann => Game.ReadAutonomy(new(Who)).Actor!;

        /// <summary>Bread is at p0, and it fills this much. The well is nowhere, or at this place. Food and water fall by one per tick.</summary>
        internal Town(int fills, int places, string shape, int way, int retention, int well = -1, string? slot = null, string? encoding = null, bool bed = false, int food = 40, int rest = 100, bool dry = false, int water = 40, int thirst = 1, int hunger = 1, int[]? lengths = null)
        {
            (this.slot, world) = (slot, World(encoding));
            Game = EngineSession.Connect(world, slot);
            Game.DefineNeed(new("food", 100, hunger)); Game.DefineNeed(new("water", 100, 1, thirst));
            if (bed) Game.DefineNeed(new("rest", 100, 1));
            Game.DefineResource(new("bread", 1_000_000)); Game.DefineResource(new("water", 1_000_000));
            Game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", fills)])); Game.DefineAction(new("drink", 1, "water", 2, 1, [new("water", 100)]));
            Game.SupplyTarget(new("bread", "bread", 900_000, 1)); Game.SupplyTarget(new("well", "water", dry ? 1 : 900_000, 1));
            var roads = Enumerable.Range(1, places - 1).Select(i => (From: shape == "star" ? 0 : i - 1, To: i)).ToArray();
            Site At(int p) => new("p" + p, [.. roads.Where(r => r.From == p).Select(r => "p" + r.To), .. roads.Where(r => r.To == p).Select(r => "p" + r.From)], p == 0 ? ["bread"] : p == well ? ["well"] : []);
            Game.SetupAutonomy(new([.. Enumerable.Range(0, places).Select(At), new("nowhere", [], well < 0 ? ["well"] : [])], Execution: "host", Retention: retention));
            int revision = 0;
            if (way > 1 || lengths != null)
                foreach (var (from, to) in roads)
                {
                    int ticks = lengths?[to - 1] ?? (shape == "far" && to > 1 ? 10 * way : way);
                    Game.ReviseHabitat(new(++revision, "connect", "p" + from, "p" + to, ticks));
                    Game.ReviseHabitat(new(++revision, "connect", "p" + to, "p" + from, ticks));
                }
            if (bed) Game.DefineSustainedActivity(new("sleep", 1, "p0", 5, 1, 50, [new("rest", 20)], StopThreshold: 95, SafeToInterruptBeforeMin: true));
            Game.BindActor(new(Who, Who, "person")); if (food >= 0) Game.AddNeed(new(Who, "food", food)); Game.AddNeed(new(Who, "water", water));
            if (bed) Game.AddNeed(new(Who, "rest", rest));
            Game.EnrollActor(new(Who, "p0"));
        }

        internal Town To(long until, bool reopen = false, Func<bool>? stop = null)
        {
            for (int same = 0; Now < until && stop?.Invoke() != true;)
            {
                Seen.Add(Ann.Place);
                if (Ann is { Waiting: true, Step: { } step }) { Log.Add(Game.RespondAutonomy(new(Who, step.Token, true))); Require(++same < 50, "The same tick again and again."); continue; }
                same = 0;
                var now = Game.ReadAutonomy(new());
                Game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1));
                for (int guard = 0; guard < 4 && Game.SustainedActivityStatus(new(Who)).Active.SingleOrDefault() is { } stay; guard++)
                    if (stay.State == "entering") Report(stay, "entered");
                    else if (stay.State == "releasing") Report(stay, "released");
                    else if (reported < Now) Report(stay, "occupied");
                if (Game.ReadBehavior(new(Who)).Levels!.Any(l => l is { NeedId: "food", Level: 0 })) Hungry++;
                if (reopen) { Game.Save(); Game.Dispose(); Game = EngineSession.Connect(world, slot); }
            }
            return this;
        }

        private int reports;
        private long reported;
        private void Report(SustainedActivityDecision stay, string phase)
        {
            reported = Now;
            Game.ReportSustainedActivity(new("town", $"r{reports++}-{Now}", Who, stay.OccurrenceId, stay.ActivityId, phase, Now, Elapsed: phase == "entered" ? 0 : (int)(Now - stay.StartedAt), SafeInterrupt: true));
        }

        internal bool Sleeps => Game.SustainedActivityStatus(new(Who)).Active.Length > 0;
        internal int Did(string action, long from = 0) => Log.Count(e => e.Tick >= from && e.Kind == "completed" && e.Step!.ActionId == action);
        public void Dispose() => Game.Dispose();
    }

    private static void SmallMeal(string slot)
    {
        // Before, the search was worth more to them than the bread every single time, and they never had more than one meal.
        foreach (string shape in new[] { "star", "line" })
            foreach (int fills in new[] { 30, 57, 100 })
                foreach (int retention in new[] { 5, 100 })
                {
                    using var town = new Town(fills, 6, shape, 1, retention).To(1_000);
                    Require(town.Hungry < 100 && town.Did("eat", 800) > 1 && town.Seen.Count == 6, $"{shape}, a meal gives {fills}, they remember {retention}: {town.Did("eat")} meals, {town.Hungry} ticks hungry, {town.Seen.Count} places.");
                }
        // Opened again in every tick, nothing changes.
        string? before = null;
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            File.Delete(slot);
            using var town = new Town(30, 6, "line", 1, 5, slot: slot, encoding: encoding).To(150, reopen: true);
            string log = JsonSerializer.Serialize(town.Log);
            before ??= JsonSerializer.Serialize(new Town(30, 6, "line", 1, 5).To(150).Log);
            Require(log == before, $"Opened again in every tick, {encoding ?? "plain"}: something else happens.");
        }
    }

    private static void LongRoad()
    {
        // The end is farther away than they can remember the bread. If they turned back after the first place each time, they'd never get past the middle.
        using var town = new Town(30, 30, "line", 4, 100).To(3_000);
        Require(town.Seen.Count == 30 && town.Did("eat", 1_500) > 2, $"They see {town.Seen.Count} of 30 places, and eat {town.Did("eat", 1_500)} times in the second half.");
    }

    // By the time the well at the far end has water, they've looked in vain very often. They still go that far again.
    private static void WaterAtLast()
    {
        using var town = new Town(30, 30, "line", 4, 100, well: 29, dry: true).To(2_000);
        Require(town.Did("drink") == 0 && town.Seen.Contains("p29"), "Setup: they've been there, and there wasn't enough.");
        town.Game.SupplyTarget(new("well", "water", 900_000, 2));
        town.To(4_000, stop: () => town.Did("drink") > 0);
        Require(town.Did("drink") == 1, $"They find it: {town.Did("eat", 2_000)} meals since then.");
    }

    // They run out of food two ticks from home, and the next place is 20 ticks farther on. They compare the time for both, so they eat first.
    private static void FartherThanHome()
    {
        using var town = new Town(30, 3, "far", 2, 100, food: 2, water: 0).To(60);
        Require(string.Join(" ", town.Log.Where(e => e.Kind is "arrived" or "completed").Take(4).Select(e => e.Step!.ActionId ?? e.SiteId)) == "p1 p0 eat p1" && town.Seen.Contains("p2"), $"First home, then on: {string.Join(" ", town.Log.Take(8).Select(e => $"{e.Tick}>{e.SiteId}{e.Step!.ActionId}"))}");
    }

    private static void WellFarAway()
    {
        // They eat on the way, and find the well about as fast as if they only looked.
        foreach (var (shape, way, latest) in new[] { ("star", 1, 125), ("star", 4, 340), ("line", 1, 90), ("line", 4, 250) })
        {
            using var town = new Town(30, 40, shape, way, 100, well: 39);
            town.To(1_000, stop: () => town.Did("drink") > 0);
            Require(town.Did("drink") == 1 && town.Now <= latest, $"{shape}, {way} ticks for each road: they drink at {town.Now}.");
        }
    }

    // As long as they aren't out of food, a small meal is no reason to stop looking for water. Otherwise they'd go back for every bite.
    private static void NotYetHungry()
    {
        using var town = new Town(100, 40, "line", 1, 100, well: 39, food: 100);
        town.To(1_000, stop: () => town.Did("drink") > 0);
        Require(town.Did("eat") == 0 && town.Did("drink") == 1 && town.Now < 45, $"They go straight on, and drink at {town.Now} after {town.Did("eat")} meals.");
        using var star = new Town(100, 40, "star", 1, 5, food: 100).To(400);
        Require(star.Did("eat") <= 5, $"They come by home all the time, but only eat {star.Did("eat")} times.");
    }

    private static void AfterSleep()
    {
        using var town = new Town(100, 8, "star", 1, 5, bed: true);
        int most = 0;
        for (long tick = 1; tick < 200 && !town.Sleeps; tick++) { town.To(tick); most = Math.Max(most, town.Ann.Lookout?.Vain ?? 0); }
        Require(most > 1, $"Setup: they've looked in vain, {most}.");
        while (town.Sleeps) town.To(town.Now + 1);
        Require(town.Ann.Lookout is { Vain: null }, $"After some sleep they look with fresh courage: {JsonSerializer.Serialize(town.Ann.Lookout)}");
    }

    // A bed is as good a reason as a meal. They haven't slept for long, and there's no water anywhere. Thirst is worse than being tired, but it doesn't get better by looking.
    private static void TiredAsWell()
    {
        using var town = new Town(100, 40, "star", 1, 5, bed: true, rest: 0, water: 0, thirst: 2);
        int slept = 0;
        for (long tick = 1; tick <= 300; tick++) { town.To(tick); slept += town.Sleeps ? 1 : 0; }
        Require(slept > 20 && town.Seen.Count == 40, $"They sleep for {slept} of 300 ticks, and see {town.Seen.Count} of 40 places.");
    }

    // The water is behind a long road, and each time they get there they've run out of food. They go home and eat. The next time they dare to go further, or they'd turn back at the same spot for good.
    private static void LongWays()
    {
        foreach (var (lengths, fills, hunger, latest) in new[] { (new[] { 1, 1, 1, 1, 1, 1, 14 }, 30, 5, 50), ([15, 20, 75], 30, 1, 250), ([20, 1, 1, 60], 30, 2, 300), ([1, 1, 1, 1, 1, 1, 60], 30, 5, 130) })
            foreach (int start in new[] { 0, 40 })
            {
                using var town = new Town(fills, lengths.Length + 1, "line", 1, 100, well: lengths.Length, food: start, water: start, hunger: hunger, lengths: lengths);
                town.To(2_000);
                long first = town.Log.FirstOrDefault(e => e.Kind == "completed" && e.Step!.ActionId == "drink")?.Tick ?? long.MaxValue;
                Require(first <= latest && town.Did("drink") > 5 && town.Did("eat") >= 3, $"Roads {string.Join(" ", lengths)}, start at {start}: they drink at {first}, {town.Did("drink")} times, and eat {town.Did("eat")} times.");
            }
    }

    // They forget the bread before they get to the end. Where they've once found some comes first again, but not each time, or they'd never see what's behind that.
    private static void SoonForgotten()
    {
        using var town = new Town(30, 4, "line", 1, 5, well: 3, food: 40, hunger: 5, dry: true, lengths: [1, 4, 3]).To(500);
        Require(town.Did("eat") > 5 && town.Did("drink") == 0, $"Setup: they've eaten {town.Did("eat")} times.");
        town.Game.SupplyTarget(new("well", "water", 900_000, 2));
        town.To(1_000);
        Require(town.Did("drink") > 0, $"They get to the end of the road: {string.Join(" ", town.Log.Where(e => e.Kind == "arrived").TakeLast(12).Select(e => e.SiteId))}");
    }

    /// <summary>A hub with a road of 4 ticks to each place around it. At the first one there's always a bite. They forget everything after five ticks.</summary>
    private static List<string> Around(int places, int gives, bool thirsty, long until, out int hungry, bool oneAtATime = false)
    {
        using var game = EngineSession.Connect(World());
        game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("water", 100, 1)); game.DefineResource(new("bread", 1_000_000)); game.DefineResource(new("water", 1));
        game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", gives)])); game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
        game.SupplyTarget(oneAtATime ? new("bread", "bread", 1, 1) { RegenUnits = 1, RegenIntervalTicks = 2, RegenCap = 1 } : new("bread", "bread", 900_000, 1));
        string[] around = [.. Enumerable.Range(1, places).Select(i => $"p{i:D2}")];
        game.SetupAutonomy(new([new("hub", around, []), .. around.Select(p => new Site(p, ["hub"], p == "p01" ? ["bread"] : []))], Execution: "host", Retention: 5));
        int map = 0;
        foreach (string p in around) { game.ReviseHabitat(new(++map, "connect", "hub", p, 4)); game.ReviseHabitat(new(++map, "connect", p, "hub", 4)); }
        game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "food", 40)); if (thirsty) game.AddNeed(new(Who, "water", 40));
        game.EnrollActor(new(Who, "hub"));
        var log = new List<string>();
        hungry = 0;
        for (var now = game.ReadAutonomy(new()); now.Tick < until; now = game.ReadAutonomy(new()))
        {
            if (game.ReadAutonomy(new(Who)).Actor is { Waiting: true, Step: { } step }) { game.RespondAutonomy(new(Who, step.Token, true)); if (step.ActionId != null || step.Destination != "hub") log.Add(step.ActionId ?? step.Destination); continue; }
            game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1));
            if (game.ReadBehavior(new(Who)).Levels!.Any(l => l is { NeedId: "food", Level: 0 })) hungry++;
        }
        return log;
    }

    // Somebody with only one need goes back to where they've found a bite as often as before. They're hardly ever hungry.
    private static void OneStall()
    {
        foreach (int places in new[] { 8, 20 })
        {
            var log = Around(places, 20, thirsty: false, 2_000, out int hungry, oneAtATime: true);
            Require(hungry < 20 && log.Count(l => l == "eat") > 50, $"{places} places: {hungry} ticks hungry, {log.Count(l => l == "eat")} bites.");
        }
    }

    // If there's no water anywhere either, they go to a few others in between, and to a few more the more often they've been back.
    private static void OthersInBetween()
    {
        var log = Around(12, 20, thirsty: true, 1_500, out _);
        var between = new List<int>();
        foreach (string at in log.SkipWhile(l => l != "eat")) if (at == "p01") between.Add(0); else if (at != "eat" && between.Count > 0) between[^1]++;
        // Sometimes they come by without being hungry. After that it's like any other place, and all of the others have their turn.
        Require(string.Join(" ", between.Where(n => n is > 0 and < 8).Take(8)) == "2 2 3 3 3 3 4 4", $"Others in between: {string.Join(" ", between)}. {string.Join(" ", log.Take(60))}");
    }

    // Each finished action counts once, and so does each time they begin to sleep, whether they've looked in vain before that or not.
    private static void EachBreakCounts()
    {
        foreach (var (fills, shape, retention, bed, hunger) in new[] { (30, "star", 100, false, 1), (57, "line", 5, false, 1), (100, "line", 5, false, 8), (100, "star", 5, true, 1), (10, "star", 5, false, 1) })
        {
            using var town = new Town(fills, 6, shape, 1, retention, bed: bed, hunger: hunger);
            town.To(100, stop: () => town.Ann.Lookout != null);
            long since = town.Now;
            int breaks = town.Ann.Lookout!.Breaks ?? 0, most = 0;
            for (long tick = since + 1; tick <= 200; tick++)
            {
                bool asleep = town.Sleeps;
                int before = town.Log.Count;
                town.To(tick);
                breaks += town.Log.Skip(before).Count(e => e.Kind == "completed") + (town.Sleeps && !asleep ? 1 : 0);
                Require((town.Ann.Lookout?.Breaks ?? 0) == Math.Min(30, breaks), $"A meal of {fills}, {shape}, they remember {retention}, at {tick}: {JsonSerializer.Serialize(town.Ann.Lookout)} instead of {breaks} breaks.");
                most = Math.Max(most, breaks);
            }
            Require(most > 1, $"Setup: {most} breaks.");
        }
    }

    // They look for food as well each time they've forgotten the bread, and each time they find enough of it. As long as they still look for water, their breaks add up.
    private static void OneOfTwoFound()
    {
        int found = 0;
        foreach (int hunger in new[] { 3, 4, 5, 6, 7 })
        {
            using var town = new Town(100, 4, "line", 1, 5, food: 100, hunger: hunger, lengths: [1, 4, 3]);
            for (long tick = 1; tick <= 300; tick++)
            {
                var before = town.Ann.Lookout;
                int events = town.Log.Count;
                town.To(tick);
                if (before?.Breaks is not int breaks || town.Ann.Lookout is not { } now) continue;
                if (now.Needs.Length < before.Needs.Length) found++;
                breaks = Math.Min(30, breaks + town.Log.Skip(events).Count(e => e.Kind == "completed"));
                Require(now.Breaks == breaks, $"Food falls by {hunger}, at {tick}: {now.Breaks} breaks instead of {breaks}.");
            }
        }
        Require(found > 3, $"Setup: they've found food {found} times.");
    }

    // However much worse the thirst is, at some point it's the bread's turn.
    private static void MuchThirstier()
    {
        using var town = new Town(100, 6, "star", 1, 5, food: 0, water: 0, thirst: 40).To(400);
        Require(town.Did("eat") > 0, "They eat.");
    }

    // How they weigh it up, step by step. Both needs are at 0.
    private static void WhatComesFirst()
    {
        foreach (var (shape, fills, first) in new[] { ("star", 90, "p1 p0 eat"), ("star", 100, "eat"), ("star", 30, "p1 p0 p2 p0 eat"), ("line", 57, "p1 p2 p3 p4") })
        {
            using var town = new Town(fills, 8, shape, 1, 100, food: 0, water: 0).To(12);
            string did = string.Join(" ", town.Log.Where(e => e.Kind is "arrived" or "completed").Select(e => e.Step!.ActionId ?? e.SiteId));
            Require(did.StartsWith(first + " ", StringComparison.Ordinal), $"{shape}, a meal gives {fills}: {did}");
        }
    }

    // The game stops them on the way. They haven't looked there, so it wasn't in vain.
    private static void StoppedOnTheWay()
    {
        using var town = new Town(30, 6, "star", 1, 5);
        town.To(100, stop: () => town.Ann is { Waiting: true, Lookout.Vain: 1 });
        int stopped = 0;
        for (; stopped < 3 && town.Ann is { Waiting: true, Step: { Purpose: "explore" } step }; stopped++)
        {
            town.Game.RespondAutonomy(new(Who, step.Token, false));
            town.To(town.Now + 100, stop: () => town.Ann.Waiting);
        }
        Require(stopped == 3 && town.Ann.Lookout is { Vain: 1 }, $"Stopped {stopped} times: {JsonSerializer.Serialize(town.Ann.Lookout)}");
    }

    // What they have right here is next to nothing compared with what they're looking for. But it's something, and they come past it all the time (#778).
    private static void Crumbs()
    {
        foreach (string shape in new[] { "star", "line" }) foreach (int fills in new[] { 1, 2, 5 }) foreach (int retention in new[] { 5, 100 })
        {
            using var town = new Town(fills, 6, shape, 1, retention).To(1_000); string told = $"{shape}, a meal gives {fills}, they remember {retention}: {town.Did("eat")} meals, {town.Seen.Count} places.";
            Require(town.Did("eat", 200) is >= 25 && town.Seen.Count == 6, told);
        }
        // It doesn't keep them from finding the well, wherever it is.
        foreach (int well in new[] { 7, 19 }) { using var town = new Town(2, 20, "line", 1, 100, well: well).To(1_500); Require(town.Did("drink", 1_000) > 1, $"The well at {well}: {town.Did("drink")} drinks, {town.Did("eat")} meals."); }
    }

    // Eating makes them dirty and washing makes them hungry. Each takes just what the other has given, so they could do both in turn for good. The well is four away.
    private static void OneUndoesTheOther()
    {
        foreach (string judgment in new[] { "exact", "own" })
        {
            using var game = EngineSession.Connect(World() with { Judgment = judgment }); foreach (string need in new[] { "food", "wash", "water" }) game.DefineNeed(new(need, 100, 1, need == "water" ? 3 : 1));
            foreach (var (does, effects) in new (string, NeedEffect[])[] { ("eat", [new("food", 2), new("wash", -1)]), ("wash", [new("wash", 2), new("food", -1)]), ("drink", [new("water", 100)]) }) { game.DefineResource(new(does, 1_000_000)); game.DefineAction(new(does, 1, does, 1, 1, effects)); game.SupplyTarget(new(does, does, 900_000, 1)); }
            game.SetupAutonomy(new([new("home", ["lane"], ["eat", "wash"]), new("lane", ["home", "well"], []), new("well", ["lane"], ["drink"])], Retention: 1_000)); game.ReviseHabitat(new(1, "connect", "home", "lane", 2)); game.ReviseHabitat(new(2, "connect", "lane", "home", 2)); game.ReviseHabitat(new(3, "connect", "lane", "well", 2)); game.ReviseHabitat(new(4, "connect", "well", "lane", 2));
            game.BindActor(new(Who, Who, "person")); foreach (string need in new[] { "food", "wash", "water" }) game.AddNeed(new(Who, need, need == "water" ? 0 : 100)); game.EnrollActor(new(Who, "home", 50)); long t = 0;
            while (t < 40 && !(game.ReadAutonomy(new(Who)).Actor is { Place: "home", Step: null } a && a.Sightings.Any(s => s.SiteId == "well"))) Play(game, ++t);
            foreach (var (need, left) in new[] { ("food", 0), ("wash", 2), ("water", 0) }) game.ReportNeedDelta(new("town", "now-" + need, Who, need, left - game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level, t, "test", "test"));
            var log = Play(game, t + 300); Require(Did(log, "eat") > 0 && Did(log, "drink") > 3, $"{judgment}, from {t}: {Did(log, "drink")} drinks, {Did(log, "eat")} meals, {Did(log, "wash")} washes. {string.Join(" ", log.Take(30).Select(e => $"{e.Tick}{e.Kind}:{e.Step?.ActionId}>{e.Step?.Destination}"))}");
        }
    }

    // The bed is six away and closes soon. If a bite takes so long that they'd come too late, they go at once.
    private static void BeforeTheBedCloses()
    {
        int bites = 0;
        for (int open = 11; open < 16; open++)
        {
            using var game = Row(7, 1_000, "sim", [("food", 100, 1, 1), ("rest", 100, 1, 3), ("use", 90, 0, 1)], ("eat", "food", 0, 2, 2), ("look", "use", 6, 1, 1)); game.DefineSustainedActivity(new("sleep", 1, "p6", 1, 5, 50, [new("rest", 20)], StopThreshold: 95, WindowStart: 0, WindowEnd: 45 + open));
            game.EnrollActor(new(Who, "p0", 50)); game.SetCommitment(new(Who, "go", "guild", 1, "look", 0, 40, 90, "look")); game.ReportDirection(new(Who, "go", 1, 1, 0, 40, "p6", "look", "town", "reported")); Play(game, 45); Require(game.ReadAutonomy(new(Who)).Actor is { Place: "p0", Sightings: var seen } && seen.Any(s => s.SiteId == "p6"), "Setup: at home, and they know the bed.");
            foreach (string need in new[] { "food", "rest" }) game.ReportNeedDelta(new("town", need, Who, need, -100, 45, "test", "test")); var log = Play(game, 45 + open); bites += log.TakeWhile(e => e.Kind != "arrived").Count(e => e.Kind == "completed");
            Require(log.Any(e => e.Kind == "sustainedStart"), $"Open for {open}: {string.Join(" ", log.Select(e => $"{e.Tick}{e.Kind}:{e.Step?.ActionId}{e.SiteId}"))}");
        }
        Require(bites == 3, $"{bites} of 5 have a bite first.");
    }

    // They've nothing left of anything, and right here are crumbs. What they need more is somewhere else: the well, or their bed.
    private static void OneBiteOnTheWay()
    {
        foreach (var (goal, way, gives, burns, expected) in new[] { ("well", 6, 0, false, 0), ("bed", 6, 0, false, 0), ("well", 6, 1, false, 1), ("well", 6, 20, false, 2), ("well", 2, 1, false, 0), ("well", 6, 20, true, 0), ("bed", 6, 1, false, 1), ("bed", 6, 20, false, 2), ("bed", 2, 1, false, 0), ("bed", 6, 20, true, 0) })
        {
            using var game = EngineSession.Connect(World()); game.DefineNeed(new("food", 100, 1)); game.DefineNeed(new("other", 100, 1, 3)); game.DefineResource(new("crumbs", 1_000)); game.DefineNeed(new("fun", 100, 1));
            // At 0, there's only something for the same need as over there. That's no reason to wait. Otherwise there's a slow meal as well, but it takes too long.
            if (gives == 0) game.DefineAction(new("sip", 1, "crumbs", 1, 1, [new("other", 1)])); else { game.DefineAction(new("feast", 1, "crumbs", 1, 9, [new("food", 90)])); game.DefineAction(new("eat", 1, "crumbs", 1, 1, [new("food", gives)])); game.DefineAction(new("play", 1, "crumbs", 1, 1, [new("fun", gives)])); } game.SupplyTarget(new("crumbs", "crumbs", 900, 1));
            game.DefineResource(new("water", 1_000)); game.DefineAction(new("drink", 1, "water", 1, 1, [new("other", 90)])); game.SupplyTarget(new("well", "water", 900, 1));
            game.DefineNeed(new("use", 100, 0)); game.DefineResource(new("view", 1_000)); game.DefineAction(new("look", 1, "view", 1, 1, [new("use", 1)])); game.SupplyTarget(new("view", "view", 900, 1));
            game.SetupAutonomy(new([new("there", ["inn"], goal == "well" ? ["view", "well"] : ["view"]), new("inn", ["there"], ["crumbs"])], Retention: 5_000)); game.ReviseHabitat(new(1, "connect", "there", "inn", way)); game.ReviseHabitat(new(2, "connect", "inn", "there", way));
            if (goal == "bed") game.DefineSustainedActivity(new("sleep", 1, "there", 1, 1, 50, [new("other", 20)], StopThreshold: 95, SafeToInterruptBeforeMin: true));
            foreach (string need in new[] { "food", "fun", "other", "use" }) { if (need == "food") game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, need, need == "use" ? 90 : 100)); }
            // They get to know the place, and then they're back at the inn with nothing left.
            game.EnrollActor(new(Who, "inn", 50)); game.SetCommitment(new(Who, "go", "guild", 1, "look", 0, 40, 90, "view")); game.ReportDirection(new(Who, "go", 1, 1, 0, 40, "there", "view", "town", "reported")); var log = new List<LifeEvent>(); long t = 0;
            void Play() { var now = game.ReadAutonomy(new()); log.AddRange(game.AdvanceAutonomy(new(now.Tick + 1, 256, now.Batch + 1)).Events); t++; }
            while (t < 45) Play(); Require(game.ReadAutonomy(new(Who)).Actor is { Place: "inn", Sightings.Length: 2 } && log.Count(e => e.Kind == "completed") == 1, "Setup: at the inn, and they know the other place.");
            foreach (string need in new[] { "food", "fun", "other" }) game.ReportNeedDelta(new("town", "gone-" + need, Who, need, -100, t, "test", "test")); if (burns) game.ReportHazard(new("fire", "site", 1, "fire", t, 1, "sky", ["inn"])); log.Clear(); for (int i = 0; i < 30; i++) Play();
            int bites = log.TakeWhile(e => e is not { Kind: "arrived", SiteId: "there" }).Count(e => e.Kind == "completed"); bool gone = log.Any(e => e is { Kind: "arrived", SiteId: "there" });
            Require(gone && bites == expected, $"{goal} {way} away, {gives} a bite, burns: {burns}. They get there: {gone}, after {bites} bites. {string.Join(" ", log.Take(12).Select(e => $"{e.Tick}{e.Kind}:{e.SiteId}{e.Step?.ActionId}"))} {string.Join(" ", game.ReadBehavior(new(Who)).Levels!)}");
        }
    }

    // Places in a row, one tick apart. All needs fall by one a tick, unless it says otherwise.
    private static EngineSession Row(int places, int retention, string execution, (string Need, int Level, int Falls, int Weight)[] needs, params (string Does, string For, int At, int Takes, int Gives)[] things)
    {
        var game = EngineSession.Connect(World()); foreach (var (need, _, falls, weight) in needs) game.DefineNeed(new(need, 100, falls, weight));
        foreach (var (does, what, _, takes, gives) in things) { game.DefineResource(new(does, 1_000_000)); game.DefineAction(new(does, 1, does, 1, takes, [new(what, gives)])); game.SupplyTarget(new(does, does, 900_000, 1)); }
        game.SetupAutonomy(new([.. Enumerable.Range(0, places).Select(i => new Site("p" + i, [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n < places).Select(n => "p" + n)], [.. things.Where(t => t.At == i).Select(t => t.Does)]))], Execution: execution, Retention: retention));
        game.BindActor(new(Who, Who, "person")); foreach (var (need, level, _, _) in needs) game.AddNeed(new(Who, need, level));
        return game;
    }

    private static List<LifeEvent> Play(EngineSession game, long until)
    {
        var log = new List<LifeEvent>(); while (game.ReadAutonomy(new()) is var now && now.Tick < until) log.AddRange(game.AdvanceAutonomy(new(now.Tick + 1, 256, now.Batch + 1)).Events);
        return log;
    }

    private static int Did(IEnumerable<LifeEvent> log, string what) => log.Count(e => e.Kind == "completed" && e.Step!.ActionId == what);

    // There's only a little food at home, and they'd love to play, but nobody has a toy. They come home to eat, and then they do eat before they go looking again, even if it takes longer than the way to the next place.
    private static void WhatTheyCameFor()
    {
        foreach (int takes in new[] { 1, 3, 9 }) foreach (int keeps in new[] { 5, 1_000 })
        {
            using var game = EngineSession.Connect(World()); game.DefineNeed(new("food", 10, 2)); game.DefineNeed(new("fun", 100, 2));
            foreach (var (does, long_, what, gives) in new[] { ("eat", takes, "food", 4), ("play", 2, "fun", 16) }) { game.DefineResource(new(does, 1_000)); game.DefineAction(new(does, 1, does, 1, long_, [new(what, gives)])); }
            game.SupplyTarget(new("eat", "eat", 900, 1)); game.SetupAutonomy(new([new("home", ["street"], ["eat"]), new("street", [], []), new("yard", ["street"], [])], Retention: keeps)); game.ReviseHabitat(new(1, "connect", "street", "yard")); game.ReviseHabitat(new(2, "connect", "street", "home", 4));
            game.BindActor(new(Who, Who, "person")); foreach (string need in new[] { "food", "fun" }) game.AddNeed(new(Who, need, 0)); game.EnrollActor(new(Who, "home"));
            var log = Play(game, 400); Require(Did(log, "eat") >= 20, $"A meal takes {takes}, they remember for {keeps}: {Did(log, "eat")} meals. {string.Join(" ", log.Take(16).Select(e => $"{e.Tick}{e.Kind}:{e.Step?.ActionId}{e.Step?.NextAction}>{e.Step?.Destination}"))}");
        }
    }

    // It's the same if the next place is close. They come for the meal, get thirsty or bored, and the next place they could look at is one step away.
    private static void CloseBy()
    {
        foreach (int takes in new[] { 3, 5 })
        {
            using var game = Row(7, 200, "sim", [("food", 0, 2, 1), ("water", 20, 5, 1), ("fun", 50, 2, 1)], ("drink", "water", 1, 1, 15), ("eat", "food", 3, takes, 15));
            game.DefineResource(new("toy", 1)); game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 20)])); game.EnrollActor(new(Who, "p6")); var log = Play(game, 1_500);
            Require(Did(log, "eat") > 100, $"A meal takes {takes}: they came for it {log.Count(e => e.Kind == "arrived" && e.Step is { Destination: "p3", NextAction: "eat" })} times and ate {Did(log, "eat")} times.");
        }
    }

    // The bread at home has never worked for them. They don't stop for it before they go to the well.
    private static void NotWhatNeverWorked()
    {
        using var game = Row(7, 1_000, "host", [("food", 0, 1, 1), ("water", 100, 0, 3)], ("eat", "food", 0, 1, 20), ("drink", "water", 6, 1, 100)); game.EnrollActor(new(Who, "p0")); var log = new List<LifeEvent>();
        void Next()
        {
            log.AddRange(Play(game, game.ReadAutonomy(new()).Tick + 1));
            if (game.ReadAutonomy(new(Who)).Actor is { Waiting: true, Step: { } step }) { bool works = step.ActionId != "eat"; game.RespondAutonomy(new(Who, step.Token, works)); }
        }
        Mind Ann() => game.ReadAutonomy(new(Who)).Actor!;
        for (int i = 0; i < 600 && !(Ann() is { Place: "p0", Step: null } a && a.Experience.Any(e => e.ActionId == "eat" && e.Losses > 2) && a.Sightings.Any(s => s.SiteId == "p6") && i > 150); i++) Next();
        Require(Ann() is { Place: "p0", Step: null }, "Setup: at home, and they know the well.");
        game.ReportNeedDelta(new("town", "thirst", Who, "water", -100, game.ReadAutonomy(new()).Tick, "test", "test")); log.Clear(); for (int i = 0; i < 8; i++) Next();
        Require(log.Any(e => e.Step?.ActionId == "drink") && log.All(e => e.Step?.ActionId != "eat"), string.Join(" ", log.Select(e => $"{e.Tick}{e.Kind}:{e.Step?.ActionId}>{e.Step?.Destination}")));
    }

    // A toy lies on the way from the well to the meal. If they stopped for it, they'd forget where they were going, and turn back when they get thirsty.
    private static void ToTheMeal()
    {
        using var game = Row(13, 1_000, "sim", [("food", 40, 1, 1), ("water", 100, 4, 3), ("fun", 0, 1, 1)], ("eat", "food", 10, 1, 20), ("play", "fun", 7, 1, 5), ("drink", "water", 0, 1, 100)); game.EnrollActor(new(Who, "p10")); var log = Play(game, 1_000);
        Require(Did(log, "eat") > 40 && Did(log, "drink") > 40, $"{Did(log, "eat")} meals, {Did(log, "drink")} drinks, {Did(log, "play")} times played.");
    }

    // At home they never get enough of two things, and the well is far away. They always find it again, however often they've been called back.
    private static void TheFarWell()
    {
        using var game = Row(8, 10, "sim", [("food", 50, 1, 1), ("wash", 50, 1, 1), ("water", 0, 1, 1)], ("eat", "food", 0, 3, 3), ("wash", "wash", 0, 3, 3), ("drink", "water", 7, 1, 100)); game.EnrollActor(new(Who, "p0")); var log = Play(game, 3_000); Require(Did(log, "drink") > 60, $"{Did(log, "drink")} drinks.");
    }

    // There are crumbs right here, the well is six away, and work begins at home soon. If a crumb would make them late for work, they leave it.
    private static void OnTimeAllTheSame()
    {
        int bites = 0;
        for (int starts = 13; starts < 20; starts++)
        {
            using var game = Row(7, 1_000, "sim", [("food", 100, 1, 1), ("water", 100, 1, 1), ("pay", 100, 0, 1)], ("eat", "food", 0, 1, 5), ("drink", "water", 6, 1, 100), ("work", "pay", 0, 1, 1), ("look", "pay", 6, 1, 1)); game.EnrollActor(new(Who, "p0", 50));
            game.SetCommitment(new(Who, "go", "guild", 1, "look", 0, 40, 90, "look")); game.ReportDirection(new(Who, "go", 1, 1, 0, 40, "p6", "look", "town", "reported")); Play(game, 45); Require(game.ReadAutonomy(new(Who)).Actor is { Place: "p0", Sightings: var seen } && seen.Any(s => s.SiteId == "p6"), "Setup: at home, and they know the well.");
            foreach (var (need, level) in new[] { ("food", 0), ("water", 6) }) game.ReportNeedDelta(new("town", need, Who, need, level - game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level, 45, "test", "test")); game.SetCommitment(new(Who, "job", "guild", 1, "work", 45 + starts, 46 + starts, 100, "work"));
            var log = Play(game, 100); Require(Did(log, "work") == 1, $"Work begins in {starts}: {string.Join(" ", log.Where(e => e.Kind is "arrived" or "completed").Take(20).Select(e => $"{e.Tick}{e.SiteId}{e.Step?.ActionId}"))}"); bites += log.TakeWhile(e => e.Kind != "arrived").Any(e => e.Kind == "completed") ? 1 : 0;
        }
        Require(bites is > 2 and < 7, $"{bites} of 7 have a bite first.");
    }

    // Only members get in. Whoever is one looks for a seat, and nobody else does (#778).
    private static void NobodysAgreement()
    {
        foreach (var (member, until) in new[] { ("ben", 90), (Who, 90), (Who, 9), (Who, 91), ("", 0) })
        {
            // Until 91 they may sit there once, and they've already done that.
            using var game = EngineSession.Connect(new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"])); game.DefineNeed(new("company", 100, 0)); game.DefineResource(new("seat", 1_000)); game.DefineAction(new("sit", 1, "seat", 1, 1, [new("company", 90)]) { AgreementOnly = true }); game.SupplyTarget(new("club", "seat", 900, 1)); game.DefineNeed(new("food", 100, 1)); game.DefineResource(new("bread", 1_000)); game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 2)])); game.SupplyTarget(new("bread", "bread", 900, 1));
            game.SetupAutonomy(new([new("home", ["lane"], ["bread", "club"]), new("lane", ["home", "yard"], []), new("yard", ["lane"], [])], Retention: 5)); foreach (string who in new[] { Who, "ben", "board" }) { game.BindActor(new(who, who, "person")); game.AddNeed(new(who, "company", who == "board" ? 100 : 0)); game.AddNeed(new(who, "food", 5)); game.EnrollActor(new(who, "home")); }
            int map = 0; foreach (var (from, to) in new[] { ("home", "lane"), ("lane", "yard") }) { game.ReviseHabitat(new(++map, "connect", from, to, 5)); game.ReviseHabitat(new(++map, "connect", to, from, 5)); }
            if (member != "")
            {
                Require(game.ReportEntitlement(new("town", "card", "guild", 1, 0, 100, true, TargetId: "club")) && game.SubmitOffer(new("p", 1, member, "board", "guild", 5, [new OfferTerm("member") { Rights = [new LinkedRight("in", "card", 0, until, ActionId: "sit", Version: 1, TargetId: "club", MaxUses: until == 91 ? 1 : null)], ValidUntil = until }])), "Setup: an offer.");
                var answer = game.ConsiderOffer(new("p", 1, member, "guild")); Require(game.AuthorizeOffer(new("p", 1, member, "guild", "member", answer.Token!, true)), $"Setup: {answer.Decision}.");
            }
            // The club closes. Whoever has a right to a seat looks for another one, and forgets again and again where they've been.
            int start = 0; if (until == 91) { while (start < 5) { start++; game.AdvanceAutonomy(new(start, 512, start)); } Require(game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "company").Level == 90, "Setup: they've had their seat."); game.ReportNeedDelta(new("town", "alone", Who, "company", -90, start, "test", "test")); }
            game.ReviseHabitat(new(++map, "detach", "home", "club"));
            var log = new List<LifeEvent>(); for (int t = start + 1; t <= 60; t++) log.AddRange(game.AdvanceAutonomy(new(t, 512, t)).Events.Where(e => e.ActorId == Who)); string went = string.Join(" ", log.Where(e => e.Kind is "arrived" or "completed").Select(e => $"{e.Kind[0]}{e.SiteId}@{e.Tick}"));
            Require((member, until) switch { (Who, 90) => log.Count(e => e.Kind == "arrived") > 7, (Who, 9) => log.Count(e => e.Kind == "arrived") <= 4, _ => log.All(e => e.Kind != "arrived") }, $"{(member == "" ? "Nobody" : member)} is a member until {until}: {went}");
        }
    }

    // With nothing else to do they go on for good, and that can be saved at any time.
    private static void Tireless(string slot)
    {
        using var town = new Town(100, 6, "star", 1, 5, slot: slot, food: -1).To(400);
        Require(town.Ann.Lookout is { Vain: > 64, Toward: not null }, $"They're still looking: {JsonSerializer.Serialize(town.Ann.Lookout)}");
        town.To(420, reopen: true);
        Require(town.Ann.Lookout is { Vain: > 64 }, "The save has it.");
    }

    private static void BrokenSaves(string slot)
    {
        using (var town = new Town(30, 6, "star", 1, 5, slot: slot))
        {
            town.To(200, stop: () => town.Ann.Lookout?.Vain == 2);
            town.Game.Save();
            Require(town.Ann.Lookout?.Vain == 2, "Setup: they've looked at two places in vain.");
        }
        foreach (var (field, most) in new[] { ("vain", 1_000_000), ("breaks", 30) })
        {
            foreach (int wrong in new[] { -1, 0, most + 1 })
                SaveEdits.Refuse(World(), slot, "Invalid search for a need.", save => save["behavior"]!["autonomy"]!["minds"]![0]!["lookout"]![field] = wrong);
            // It doesn't get higher than that, or the next save couldn't be opened.
            SaveEdits.Open(World(), slot, save => save["behavior"]!["autonomy"]!["minds"]![0]!["lookout"]![field] = most, game =>
            {
                for (int i = 0; i < 600; i++)
                {
                    if (game.ReadAutonomy(new(Who)).Actor is { Waiting: true, Step: { } step }) game.RespondAutonomy(new(Who, step.Token, true));
                    else { var now = game.ReadAutonomy(new()); game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1)); }
                    var looks = game.ReadAutonomy(new(Who)).Actor!.Lookout;
                    Require(looks == null || !(looks.Vain > 1_000_000) && !(looks.Breaks > 30), $"Too high: {JsonSerializer.Serialize(looks)}");
                }
            });
        }
        SaveEdits.Open(World(), slot, save => save["behavior"]!["autonomy"]!["minds"]![0]!["lookout"]!.AsObject().Remove("vain"));
    }
}
