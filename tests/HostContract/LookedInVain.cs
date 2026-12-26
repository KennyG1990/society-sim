#nullable enable
using System.Text.Json;
using System.Text.Json.Nodes;
using SocietySim.Hosting;

/// <summary>#608: whoever looks in vain for one need expects less of the next place each time, so what they can have right here comes first.</summary>
internal static class LookedInVainContract
{
    private const string Who = "ann";
    private static HostManifest World(string? encoding = null) => new(1, "town", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding };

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
        MuchThirstier();
        WhatComesFirst();
        StoppedOnTheWay();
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
        foreach (var (lengths, fills, hunger, latest) in new[] { (new[] { 1, 1, 1, 1, 1, 1, 14 }, 30, 5, 50), ([15, 20, 75], 30, 1, 250), ([20, 1, 1, 60], 30, 2, 300) })
            foreach (int start in new[] { 0, 40 })
            {
                using var town = new Town(fills, lengths.Length + 1, "line", 1, 100, well: lengths.Length, food: start, water: start, hunger: hunger, lengths: lengths);
                town.To(2_000);
                long first = town.Log.FirstOrDefault(e => e.Kind == "completed" && e.Step!.ActionId == "drink")?.Tick ?? long.MaxValue;
                Require(first <= latest && town.Did("drink") > 5 && town.Did("eat") > 3, $"Roads {string.Join(" ", lengths)}, start at {start}: they drink at {first}, {town.Did("drink")} times, and eat {town.Did("eat")} times.");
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
