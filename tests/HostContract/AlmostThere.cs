#nullable enable
using SocietySim.Hosting;

/// <summary>#617: whoever is already on the way only turns around for something that brings more for the time it still takes.</summary>
internal static class AlmostThereContract
{
    private const string Who = "ann";

    public static void Check(string directory)
    {
        FoodAndWater();
        ReallyUrgent();
        BesideIt();
        BestOfThree();
        InTimeForLunch();
        AlreadyGone();
        AJobLater();
        AtTheWell();
        Reopened(directory);
        Console.WriteLine("PASS: #617 nobody turns back right in front of a small meal, each time");
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    private sealed class Road : IDisposable
    {
        private readonly HostManifest world;
        private readonly string? slot;
        internal EngineSession Game { get; private set; }
        internal List<LifeEvent> Log { get; } = [];
        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Ann => Game.ReadAutonomy(new(Who)).Actor!;

        /// <summary>A row of places p0, p1 … with water at p0 and a bite at the end.</summary>
        internal Road(int bite, int away, int thirst, int food = 40, int water = 100, string? slot = null, string? encoding = null)
        {
            (this.slot, world) = (slot, new(1, "road", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { CheckpointEncoding = encoding });
            Game = EngineSession.Connect(world, slot);
            Game.DefineNeed(new("food", 100, 1)); Game.DefineNeed(new("water", 100, thirst, 3));
            Game.DefineResource(new("snack", 1_000_000)); Game.DefineResource(new("water", 1_000_000));
            Game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", bite)])); Game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
            // Nobody ever does this if they can have the whole bite.
            Game.DefineAction(new("lick", 1, "snack", 1, 1, [new("food", 1)]));
            Game.SupplyTarget(new("snack", "snack", 900_000, 1)); Game.SupplyTarget(new("well", "water", 900_000, 1));
            Game.SetupAutonomy(new([.. Enumerable.Range(0, away + 1).Select(i => new Site("p" + i, [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n <= away).Select(n => "p" + n)], i == 0 ? ["well"] : i == away ? ["snack"] : []))], Retention: 1_000));
            Game.BindActor(new(Who, Who, "person")); Game.AddNeed(new(Who, "food", food)); Game.AddNeed(new(Who, "water", water)); Game.EnrollActor(new(Who, "p0"));
        }

        internal Road To(long until)
        {
            while (Now < until)
            {
                Log.AddRange(Game.AdvanceAutonomy(new(Now + 1, 512, Game.ReadAutonomy(new()).Batch + 1)).Events);
                if (slot == null) continue;
                Game.Save(); Game.Dispose(); Game = EngineSession.Connect(world, slot);
            }
            return this;
        }
        internal int Did(string action, long from = 0) => Log.Count(e => e.Tick >= from && e.Kind == "act" && e.Step!.ActionId == action);
        public override string ToString() => string.Join(" ", Log.Where(e => e.Kind is "arrived" or "act").TakeLast(40).Select(e => e.Kind == "act" ? $"{e.Tick}:{e.Step!.ActionId}" : $"{e.Tick}>{e.SiteId}"));
        public void Dispose() => Game.Dispose();
    }

    // The water is at home, and a bite is some way off. By the time they're nearly there they're thirsty again, and a whole drink is worth more than the bite. But it's all the way back.
    private static void FoodAndWater()
    {
        foreach (int bite in new[] { 8, 15, 30 }) foreach (int away in new[] { 3, 6 }) foreach (int thirst in new[] { 2, 4 })
        {
            using var road = new Road(bite, away, thirst).To(600);
            Require(road.Did("nibble", 300) > 7 && road.Did("drink", 300) > 10, $"A bite of {bite}, {away} away, thirst {thirst}: {road.Did("nibble", 300)} bites, {road.Did("drink", 300)} drinks. {road}");
        }
    }

    // What they're on the way to is in the save already. Opened again in every tick, they live the same life.
    private static void Reopened(string directory)
    {
        using var steady = new Road(8, 6, 4).To(150);
        foreach (string? encoding in new[] { null, "br1", "br2" })
        {
            using var road = new Road(8, 6, 4, slot: Path.Combine(directory, $"road-{encoding}.sim"), encoding: encoding).To(150);
            Require(road.ToString() == steady.ToString() && road.Did("nibble") > 2, $"{encoding ?? "plain"}: {road} instead of {steady}");
        }
    }

    // They're suddenly very thirsty. If they've just set off, the well is right behind them, and otherwise it's a bit farther than the bite. That's worth it to them either way.
    private static void ReallyUrgent()
    {
        foreach (int at in new[] { 1, 5 })
        {
            using var road = new Road(8, 9, 1).To(300);
            for (int i = 0; i < 200 && !(road.Ann.Place == "p" + at && road.Ann.Step?.Destination == "p" + (at + 1)); i++) road.To(road.Now + 1);
            Require(road.Ann.Step?.Destination == "p" + (at + 1), $"Setup: on the way to the bite. {road}");
            long now = road.Now;
            road.Game.ReportNeedDelta(new("road", "sun", Who, "water", -road.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "water").Level, now, "guild", "sun"));
            road.To(now + 2 * at + 4);
            Require(road.Did("drink", now) > 0 && road.Did("nibble", now) == 0, $"Back to the well from p{at}, since {now}: {road}");
        }
    }

    // There's a stall with a bigger bite right beside the small one by now. They were on the way to the small one, but that's no reason not to take the better.
    private static void BesideIt()
    {
        using var road = new Road(8, 6, 1).To(300);
        road.Game.DefineResource(new("pie", 1_000)); road.Game.DefineAction(new("feast", 1, "pie", 1, 1, [new("food", 60)])); road.Game.SupplyTarget(new("pie", "pie", 500, 1));
        for (int i = 0; i < 200 && road.Ann is not { Place: "p2", Step.Destination: "p3" }; i++) road.To(road.Now + 1);
        road.Game.ReviseHabitat(new(1, "attach", "p6", "pie"));
        long now = road.Now;
        road.To(now + 8);
        Require(road.Did("feast", now) > 0 && road.Did("nibble", now) == 0, $"They take the pie, since {now}: {road}");
    }

    // The same when they're thirsty as well. The drink is worth the most to them, but it's far away. That's no reason to overlook the pie, which is better than the bite and right beside it.
    private static void BestOfThree()
    {
        foreach (bool job in new[] { false, true })
        {
            using var road = new Road(8, 6, 1).To(300);
            if (job)
            {
                road.Game.DefineResource(new("bell", 1_000)); road.Game.DefineNeed(new("duty", 100, 0)); road.Game.AddNeed(new(Who, "duty", 100));
                road.Game.DefineAction(new("ring", 1, "bell", 1, 1, [new("duty", 1)])); road.Game.SupplyTarget(new("bell", "bell", 500, 1)); road.Game.ReviseHabitat(new(1, "attach", "p0", "bell"));
                Require(road.Game.SetCommitment(new(Who, "bell", "guild", 1, "ring", 900, 920, 100, "bell")), "Setup: a promise.");
            }
            road.Game.DefineResource(new("pie", 1_000)); road.Game.DefineAction(new("feast", 1, "pie", 1, 1, [new("food", 20)])); road.Game.SupplyTarget(new("pie", "pie", 500, 1));
            for (int i = 0; i < 200 && road.Ann is not { Place: "p4", Step.Destination: "p5" }; i++) road.To(road.Now + 1);
            // She only sees the pie when she gets there. The drink is worth the most to her then, but it takes seven ticks, and the other two take one.
            long now = road.Now;
            road.Game.ReviseHabitat(new(job ? 2 : 1, "attach", "p6", "pie"));
            foreach (var (need, level) in new[] { ("food", 1), ("water", 62) }) road.Game.ReportNeedDelta(new("road", "sun-" + need, Who, need, level - road.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level, now, "guild", "sun"));
            road.To(now + 3);
            Require(road.Did("feast", now) > 0 && road.Did("nibble", now) == 0, $"They take the pie, since {now}, a job: {job}. {road}");
        }
    }

    // The same with something promised for later. The bite they're on the way to would make them late, so they don't go on just because they've set off.
    private static void InTimeForLunch()
    {
        using var road = new Road(8, 6, 1).To(300);
        road.Game.DefineResource(new("bell", 1_000)); road.Game.DefineNeed(new("duty", 100, 0)); road.Game.AddNeed(new(Who, "duty", 100));
        road.Game.DefineAction(new("ring", 1, "bell", 1, 1, [new("duty", 1)])); road.Game.SupplyTarget(new("bell", "bell", 500, 1)); road.Game.ReviseHabitat(new(1, "attach", "p0", "bell"));
        for (int i = 0; i < 200 && road.Ann is not { Place: "p0", Step.Destination: "p1" }; i++) road.To(road.Now + 1);
        road.Game.ReportNeedDelta(new("road", "snack", Who, "food", 60 - road.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "food").Level, road.Now, "guild", "a snack"));
        long now = road.Now;
        Require(road.Game.SetCommitment(new(Who, "bell", "guild", 1, "ring", now + 8, now + 10, 100, "bell")), "Setup: a promise.");
        road.To(now + 12);
        Require(road.Ann.Goals!.Single().Fulfilled != null, $"They ring the bell at {now + 8}: {road}");
    }

    // They've promised something for much later, and that's worth more to them than the bite. There's plenty of time for it, so it's no reason to turn around either.
    private static void AJobLater()
    {
        using var road = new Road(8, 6, 4);
        road.Game.DefineResource(new("bell", 1_000)); road.Game.DefineNeed(new("duty", 100, 0)); road.Game.AddNeed(new(Who, "duty", 100));
        road.Game.DefineAction(new("ring", 1, "bell", 1, 1, [new("duty", 1)])); road.Game.SupplyTarget(new("bell", "bell", 500, 1)); road.Game.ReviseHabitat(new(1, "attach", "p0", "bell"));
        Require(road.Game.SetCommitment(new(Who, "bell", "guild", 1, "ring", 700, 720, 100, "bell")), "Setup: a promise.");
        road.To(600);
        Require(road.Did("nibble", 300) > 7 && road.Did("drink", 300) > 10, $"A job at 700: {road.Did("nibble", 300)} bites, {road.Did("drink", 300)} drinks. {road}");
    }

    // They've eaten at home very often, so they know what they get there, and they've never tried this well. But now they stand right in front of it, with nothing left of either.
    private static void AtTheWell()
    {
        using var game = EngineSession.Connect(new(1, "well", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]));
        game.DefineNeed(new("food", 100, 5)); game.DefineNeed(new("water", 100, 0)); game.DefineResource(new("bread", 1_000_000)); game.DefineResource(new("water", 1_000_000));
        game.DefineAction(new("eat", 1, "bread", 1, 1, [new("food", 57)])); game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
        game.SupplyTarget(new("bread", "bread", 900_000, 1)); game.SupplyTarget(new("well", "water", 900_000, 1));
        game.SetupAutonomy(new([new("home", ["road"], ["bread"]), new("road", ["home", "yard"], []), new("yard", ["road"], ["well"])], Retention: 5_000));
        int map = 0;
        foreach (var (from, to, ticks) in new[] { ("home", "road", 6), ("road", "yard", 8) }) { game.ReviseHabitat(new(++map, "connect", from, to, ticks)); game.ReviseHabitat(new(++map, "connect", to, from, ticks)); }
        game.BindActor(new(Who, Who, "person")); game.AddNeed(new(Who, "food", 60)); game.AddNeed(new(Who, "water", 100)); game.EnrollActor(new(Who, "home"));
        List<LifeEvent> log = [];
        void To(long until) { for (var now = game.ReadAutonomy(new()); now.Tick < until; now = game.ReadAutonomy(new())) log.AddRange(game.AdvanceAutonomy(new(now.Tick + 1, 512, now.Batch + 1)).Events); }
        To(300);
        game.ReportNeedDelta(new("well", "sun", Who, "water", -100, 300, "guild", "sun"));
        To(500);
        Require(log.Count(e => e.Kind == "completed" && e.Step!.ActionId == "eat") > 20 && log.Any(e => e.Kind == "completed" && e.Step!.ActionId == "drink"), $"They drink: {string.Join(" ", log.Where(e => e.Tick >= 300 && e.Kind is "arrived" or "act").Select(e => $"{e.Tick}>{e.SiteId}").Take(30))}");
    }

    // Halfway they hear that the stall is gone. Then it's no reason to go on.
    private static void AlreadyGone()
    {
        using var road = new Road(8, 6, 1).To(300);
        for (int i = 0; i < 200 && road.Ann is not { Place: "p2", Step.Destination: "p3" }; i++) road.To(road.Now + 1);
        road.Game.ReviseHabitat(new(1, "detach", "p6", "snack"));
        long now = road.Now;
        road.To(now + 60);
        Require(road.Did("nibble", now) == 0 && road.Did("drink", now) > 0, $"There's nothing left, since {now}: {road}");
    }
}
