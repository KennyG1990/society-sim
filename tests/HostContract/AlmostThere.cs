#nullable enable
using System.Text.Json;
using SocietySim.Hosting;

/// <summary>#617: whoever is already on the way only turns around for something that brings more for the time it still takes.</summary>
internal static partial class AlmostThereContract
{
    private const string Who = "ann";

    public static void Check(string directory)
    {
        FoodAndWater();
        QuickAndSlow();
        NoSlowMeal();
        LooksAround();
        InTimeForAGoal();
        DrinksBeforeTheGoal();
        TwoSteps();
        NothingLongInBetween();
        TooLateForTheBite();
        LateForSomethingWorthMore();
        WorthTheTrip();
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
        internal Road(int bite, int away, int thirst, int food = 40, int water = 100, string? slot = null, string? encoding = null, int weight = 3, bool meal = false, int desk = 0, bool shop = false, int buying = 1, bool toy = false, int stone = 0, int carving = 0, int fame = 0)
        {
            (this.slot, world) = (slot, new(1, "road", ["actorIds", "opportunities", "actionOutcomes"], stone > 0 ? ["identity", "behavior", "deliberation"] : ["identity", "behavior"]) { Judgment = "exact", CheckpointEncoding = encoding });
            Game = EngineSession.Connect(world, slot);
            Game.DefineNeed(new("food", 100, 1)); Game.DefineNeed(new("water", 100, thirst, weight));
            Game.DefineResource(new("snack", 1_000_000)); Game.DefineResource(new("water", 1_000_000));
            Game.DefineAction(new("nibble", 1, "snack", 1, 1, [new("food", bite)])); Game.DefineAction(new("drink", 1, "water", 1, 1, [new("water", 100)]));
            // Nobody ever does this if they can have the whole bite.
            Game.DefineAction(new("lick", 1, "snack", 1, 1, [new("food", 1)]));
            // The same pot can also give them a whole meal, but that takes long.
            if (meal) Game.DefineAction(new("dine", 1, "snack", 1, 20, [new("food", 60)]));
            // Farther along the road there's work. It pays, but it makes them hungry, so they need a bite before.
            int last = away + desk + (shop ? 1 : 0);
            if (desk > 0) { Game.DefineNeed(new("pay", 100, 1)); Game.DefineResource(new("shift", 1_000_000)); Game.DefineAction(new("work", 1, "shift", 1, 1, [new("pay", 5), new("food", -1)])); Game.SupplyTarget(new("desk", "shift", 900_000, 1)); }
            // Or there's nothing in the pot, but a stall where they can earn something, and right behind it a counter where they can spend it. Earning by itself isn't worth it to them.
            if (shop)
            {
                Game.DefineNeed(new("coin", 10, 0)); foreach (string what in new[] { "stall", "counter" }) { Game.DefineResource(new(what, 1_000_000)); Game.SupplyTarget(new(what, what, 900_000, 1)); }
                Game.DefineAction(new("earn", 1, "stall", 1, 1, [new("coin", 5)], Cost: 1_000)); Game.DefineAction(new("buy", 1, "counter", 1, buying, [new("coin", -5), new("food", bite)]));
            }
            // Something they miss as well, but they've never seen where to find it.
            if (toy) { Game.DefineNeed(new("fun", 100, 0, 2)); Game.DefineResource(new("toy", 1_000)); Game.DefineAction(new("play", 1, "toy", 1, 1, [new("fun", 100)])); Game.SupplyTarget(new("toy", "toy", 500, 1)); }
            // And a stone on the way, for somebody with a goal.
            if (stone > 0) { Game.DefineNeed(new("fame", 100, 0)); Game.DefineResource(new("stone", 1_000)); Game.DefineAction(new("carve", 1, "stone", 1, carving, [new("fame", fame)])); Game.SupplyTarget(new("stone", "stone", 500, 1)); }
            Game.SupplyTarget(new("snack", "snack", 900_000, 1)); Game.SupplyTarget(new("well", "water", 900_000, 1));
            Game.SetupAutonomy(new([.. Enumerable.Range(0, last + 1).Select(i => new Site("p" + i, [.. new[] { i - 1, i + 1 }.Where(n => n >= 0 && n <= last).Select(n => "p" + n)], i == 0 ? ["well"] : i == away ? [shop ? "stall" : "snack"] : i == last ? [shop ? "counter" : "desk"] : i == stone && stone > 0 ? ["stone"] : [])), .. toy ? new[] { new Site("nowhere", [], ["toy"]) } : []], Retention: 1_000));
            Game.BindActor(new(Who, Who, "person")); Game.AddNeed(new(Who, "food", food)); Game.AddNeed(new(Who, "water", water)); if (desk > 0) Game.AddNeed(new(Who, "pay", 50)); if (shop) Game.AddNeed(new(Who, "coin", 0)); if (toy) Game.AddNeed(new(Who, "fun", 100)); if (stone > 0) Game.AddNeed(new(Who, "fame", 100)); Game.EnrollActor(new(Who, "p0"));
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
        /// <summary>Goes on until they've just set off from one place to the next, on their way to the end of the road.</summary>
        internal Road At(int place)
        {
            for (int i = 0; i < 400 && !(Ann.Place == "p" + place && Ann.Step?.Destination == "p" + (place + 1)); i++) To(Now + 1);
            Require(Ann.Place == "p" + place && Ann.Step?.Destination == "p" + (place + 1), $"Setup: on the way from p{place}. {this}");
            return this;
        }
        internal void Set(string need, int level) => Game.ReportNeedDelta(new("road", $"{need}-{Now}", Who, need, level - Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level, Now, "guild", "set"));
        internal long? After(long from, string action) => Log.FirstOrDefault(e => e.Tick >= from && e.Kind == "act" && e.Step!.ActionId == action)?.Tick - from;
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

    // At the end of the road there's also something that takes long: a whole meal in the same pot, or work farther on that they need a bite for. Going back for a drink is better than that, but not better than the bite. So they take that at least.
    private static void QuickAndSlow()
    {
        foreach (bool meal in new[] { true, false })
        {
            using var road = new Road(8, meal ? 12 : 6, 4, meal: meal, desk: meal ? 0 : 4).To(1_200);
            Require(road.Did("nibble") + road.Did("dine") >= 40 && road.Did("drink") > 20, $"{(meal ? "A meal" : "Work")}: {road.Did("nibble")} bites, {road.Did("dine")} meals, {road.Did("drink")} drinks. {road}");
        }
        // Here they need both steps to get something to eat. On the way to the first one that counts just the same.
        using var buys = new Road(10, 6, 2, shop: true).To(1_200);
        Require(buys.Did("buy") >= 40 && buys.Did("drink") > 20, $"They earn and buy: {buys.Did("buy")} purchases, {buys.Did("drink")} drinks. {buys}");
    }

    // They're two steps from something to eat: they have to earn it first, and that takes four ticks altogether. A drink is worth a bit more to them, but it takes six. If they're a lot thirstier, it's worth more for the time as well.
    private static void TwoSteps()
    {
        foreach (int water in new[] { 60, 50 })
        {
            using var road = new Road(30, 6, 2, shop: true).To(400);
            for (int i = 0; i < 300 && road.Ann is not { Place: "p4", Step.Destination: "p5" }; i++) road.To(road.Now + 1);
            Require(road.Ann is { Place: "p4", Step.NextAction: "earn" }, $"Setup: on the way to the stall. {road}");
            long now = road.Now;
            foreach (var (need, level) in new[] { ("food", 30), ("water", water) }) road.Game.ReportNeedDelta(new("road", "sun-" + need, Who, need, level - road.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level, now, "guild", "sun"));
            road.To(now + 12);
            string first = road.Log.First(e => e.Tick >= now && e.Kind == "act").Step!.ActionId!;
            Require(first == (water == 60 ? "earn" : "drink"), $"With {water} water left, first they {first}, since {now}: {road}");
        }
        // The second step can take long. Then a drink brings more for its time, although they're nearly at the first one.
        using var slow = new Road(30, 6, 2, shop: true, buying: 20).To(400).At(4);
        Require(slow.Ann.Step?.NextAction == "earn", $"Setup: on the way to the stall. {slow}");
        long then = slow.Now;
        slow.Set("food", 30); slow.Set("water", 60); slow.To(then + 12);
        Require(slow.Log.First(e => e.Tick >= then && e.Kind == "act").Step!.ActionId == "drink", $"Buying takes 20 ticks, since {then}: {slow}");
    }

    // They've nothing left to drink, and the pot is right in front of them. They take the bite, but not the meal that takes 20 ticks.
    private static void NoSlowMeal()
    {
        using var road = new Road(20, 8, 1, weight: 1, meal: true).To(100).At(7);
        long now = road.Now;
        road.Set("food", 45); road.Set("water", 0); road.To(now + 12);
        Require(road.After(now, "nibble") <= 2 && road.After(now, "drink") <= 12 && road.Did("dine", now) == 0, $"A bite and then a drink, since {now}: {road}");
    }

    // There's nothing left to drink, and nothing left of a third thing that they'd have to look for. On the way to the bite, that has to be worth more for its way than the bite is for its own.
    private static void LooksAround()
    {
        foreach (var (food, left, far) in new[] { (45, 1, 40), (0, 4, 10) })
        {
            using var road = new Road(30, 20, 1, weight: 1, toy: true).To(150).At(20 - left - 1);
            long now = road.Now;
            foreach (var (from, to, map) in new[] { ("p" + (20 - left), "nowhere", 1), ("nowhere", "p" + (20 - left), 2) }) road.Game.ReviseHabitat(new(map, "connect", from, to, far));
            road.Set("food", food); road.Set("water", 0); road.Set("fun", 0); road.To(now + 120);
            Require(far == 40 ? road.After(now, "drink") <= 30 : road.After(now, "play") <= 15, $"Something unknown {far} ticks away, the bite {left}, food {food}: they drink after {road.After(now, "drink")} and play after {road.After(now, "play")}. {road}");
        }
    }

    // They've a goal that's due soon, and what it takes is right here. For its time it's worth more than the bite, which is still some way off.
    private static void InTimeForAGoal()
    {
        using var road = new Road(50, 30, 1, weight: 1, stone: 24, carving: 5, fame: 30).To(150).At(23);
        long now = road.Now + 1;
        road.Set("food", 45); road.Set("water", 0); road.Set("fame", 0);
        Require(road.Game.SetAmbition(new(Who, "fame", 1, now + 6, 1, Depth: 3)), "Setup: a goal.");
        road.To(now + 40);
        Require(road.After(now, "carve") <= 1, $"They carve at once, since {now}: {road}");
    }

    // Here they've thought the goal through, and it has a lot of time. With nothing left to drink it has to wait, also if they take a bite first.
    private static void DrinksBeforeTheGoal()
    {
        using var road = new Road(50, 15, 1, weight: 1, stone: 14, carving: 5, fame: 60).To(150).At(13);
        long now = road.Now + 1;
        road.Set("food", 45); road.Set("water", 0); road.Set("fame", 0);
        Require(road.Game.SetAmbition(new(Who, "fame", 1, now + 300, 5, Depth: 3) { Rivals = [] }), "Setup: a goal.");
        road.To(now + 100);
        Require(road.After(now, "drink") < road.After(now, "carve"), $"They drink after {road.After(now, "drink")} and carve after {road.After(now, "carve")}, since {now}: {road}");
    }

    // They've nothing left to drink, but the bite is right here, so they take it first. That's no reason to begin something long here that's worth less to them than the drink: a job they've promised, or a nap.
    private static void NothingLongInBetween()
    {
        foreach (string what in new[] { "nothing", "a job", "a job, promised for later", "a nap", "a nap, and a job, promised for later" })
        {
            using var road = new Road(15, 9, 1, weight: 1);
            road.Game.DefineNeed(new("rest", 100, 0)); road.Game.DefineNeed(new("duty", 100, 0)); road.Game.AddNeed(new(Who, "rest", 100)); road.Game.AddNeed(new(Who, "duty", 100));
            road.Game.DefineResource(new("bell", 1_000)); road.Game.DefineAction(new("ring", 1, "bell", 1, 60, [new("duty", 1)])); road.Game.SupplyTarget(new("bell", "bell", 500, 1)); road.Game.ReviseHabitat(new(1, "attach", "p8", "bell"));
            road.Game.DefineSustainedActivity(new("nap", 1, "p8", 1, 1, 60, [new("rest", 1)], Importance: 50));
            road.To(200);
            for (int i = 0; i < 300 && road.Ann is not { Place: "p7", Step.Destination: "p8" }; i++) road.To(road.Now + 1);
            Require(road.Ann is { Place: "p7", Step.Destination: "p8" }, $"Setup: on the way to the bite. {road}");
            long now = road.Now;
            void Set(string need, int level) => road.Game.ReportNeedDelta(new("road", need + now, Who, need, level - road.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level, now, "guild", "set"));
            Set("water", 0); Set("food", 5);
            if (what.StartsWith("a nap")) Set("rest", 20);
            if (what.Contains("a job")) Require(road.Game.SetCommitment(new(Who, "bell", "guild", 1, "ring", what == "a job" ? now : now + 100, now + 500, 60, "bell")), "Setup: a promise.");
            road.To(now + 1);
            Require(!what.Contains("a job") || road.Ann is { Step.NextAction: "nibble", Choice: { Reason: "need", Value: > 0 and < 8_000 } }, $"And so is the choice, {what}: {JsonSerializer.Serialize(road.Ann.Choice)} {JsonSerializer.Serialize(road.Ann.Step)}");
            road.To(now + 2);
            Require(road.Game.ReadBehavior(new(Who)).LastDecision?.Intent is { ActionId: "nibble", Score: > 0 and < 8_000 }, $"What the bite is worth is written down, not the drink: {JsonSerializer.Serialize(road.Game.ReadBehavior(new(Who)).LastDecision)}");
            road.To(now + 80);
            long? drinks = road.Log.FirstOrDefault(e => e.Tick >= now && e.Kind == "act" && e.Step!.ActionId == "drink")?.Tick - now;
            Require(road.Did("nibble", now) > 0 && drinks <= 13, $"Nothing left to drink, and {what}: they drink after {drinks}. {road}");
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
        // The meal is right in front of them and worth nearly as much as the drink, but it takes 20 ticks.
        using var slow = new Road(1, 3, 1, meal: true).To(100);
        for (int i = 0; i < 300 && slow.Ann is not { Place: "p1", Step.Destination: "p2" }; i++) slow.To(slow.Now + 1);
        long then = slow.Now;
        foreach (var (need, level) in new[] { ("food", 5), ("water", 45) }) slow.Game.ReportNeedDelta(new("road", "sun-" + need, Who, need, level - slow.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level, then, "guild", "sun"));
        slow.To(then + 5);
        Require(slow.Did("drink", then) > 0 && slow.Did("dine", then) == 0, $"A drink before the long meal, since {then}: {slow}");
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
        foreach (int water in new[] { 100, 60 })
        {
            using var road = new Road(8, 6, 1).To(300);
            road.Game.DefineResource(new("bell", 1_000)); road.Game.DefineNeed(new("duty", 100, 0)); road.Game.AddNeed(new(Who, "duty", 100));
            road.Game.DefineAction(new("ring", 1, "bell", 1, 1, [new("duty", 1)])); road.Game.SupplyTarget(new("bell", "bell", 500, 1)); road.Game.ReviseHabitat(new(1, "attach", "p0", "bell"));
            for (int i = 0; i < 200 && road.Ann is not { Place: "p0", Step.Destination: "p1" }; i++) road.To(road.Now + 1);
            road.Game.ReportNeedDelta(new("road", "snack", Who, "food", 60 - road.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "food").Level, road.Now, "guild", "a snack"));
            if (water < 100) road.Game.ReportNeedDelta(new("road", "sun", Who, "water", water - road.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == "water").Level, road.Now, "guild", "sun"));
            long now = road.Now;
            Require(road.Game.SetCommitment(new(Who, "bell", "guild", 1, "ring", now + 8, now + 10, 100, "bell")), "Setup: a promise.");
            road.To(now + 12);
            Require(road.Ann.Goals!.Single().Fulfilled != null, $"They ring the bell at {now + 8}: {road}");
        }
    }

    // The bite is nearer and worth more for the time than a drink, but it would make them late for what they've promised. A drink wouldn't, so they turn around for that.
    private static void TooLateForTheBite()
    {
        using var road = new Road(8, 6, 1).To(300);
        road.Game.DefineResource(new("bell", 1_000)); road.Game.DefineNeed(new("duty", 100, 0)); road.Game.AddNeed(new(Who, "duty", 100));
        road.Game.DefineAction(new("ring", 1, "bell", 1, 1, [new("duty", 1)])); road.Game.SupplyTarget(new("bell", "bell", 500, 1)); road.Game.ReviseHabitat(new(1, "attach", "p0", "bell"));
        for (int i = 0; i < 200 && road.Ann is not { Place: "p3", Step.Destination: "p4" }; i++) road.To(road.Now + 1);
        long now = road.Now;
        foreach (var (need, level) in new[] { ("food", 10), ("water", 80) }) road.Game.ReportNeedDelta(new("road", "sun-" + need, Who, need, level - road.Game.ReadBehavior(new(Who)).Levels!.Single(l => l.NeedId == need).Level, now, "guild", "sun"));
        Require(road.Game.SetCommitment(new(Who, "bell", "guild", 1, "ring", now + 7, now + 9, 100, "bell")), "Setup: a promise.");
        road.To(now + 11);
        Require(road.Ann.Goals!.Single().Fulfilled != null && road.Log.First(e => e.Tick >= now && e.Kind == "act").Step!.ActionId == "drink", $"A drink and then the bell at {now + 7}: {road}");
    }

    // What they've promised is worth more to them than the bite, but less than a drink. The bite is right here, and still it would make them late.
    private static void LateForSomethingWorthMore()
    {
        using var road = new Road(12, 6, 1, weight: 1).To(300);
        road.Game.DefineResource(new("bell", 1_000)); road.Game.DefineNeed(new("duty", 100, 0)); road.Game.AddNeed(new(Who, "duty", 100));
        road.Game.DefineAction(new("ring", 1, "bell", 1, 1, [new("duty", 1)])); road.Game.SupplyTarget(new("bell", "bell", 500, 1)); road.Game.ReviseHabitat(new(1, "attach", "p0", "bell"));
        long now = road.At(4).Now;
        road.Set("food", 5); road.Set("water", 30);
        Require(road.Game.SetCommitment(new(Who, "bell", "guild", 1, "ring", now + 6, now + 8, 70, "bell")), "Setup: a promise.");
        road.To(now + 12);
        Require(road.Ann.Goals!.Single().Fulfilled != null, $"They ring the bell at {now + 6}: {road}");
    }

    // In a storm it's written down what a trip for a goal is worth, so that they don't turn around for less. For the bite that's what the bite is worth.
    private static void WorthTheTrip()
    {
        using var road = new Road(50, 15, 1, weight: 1, stone: 3, carving: 5, fame: 60).To(150).At(12);
        Require(road.Game.ReportHazard(new("rain", "global", 1, "rain", road.Now, road.Now + 500, 1, "watch")), "Setup: some rain.");
        Require(road.Game.SetAmbition(new(Who, "fame", 1, road.Now + 300, 1, Depth: 3)), "Setup: a goal.");
        road.Set("food", 45); road.Set("water", 0); road.To(road.Now + 1);
        Require(road.Ann.Step is { NextAction: "nibble", Worth: > 0 and < 8_000 }, $"What the bite is worth: {JsonSerializer.Serialize(road.Ann.Step)}. {road}");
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
        using var game = EngineSession.Connect(new(1, "well", ["actorIds", "opportunities", "actionOutcomes"], ["identity", "behavior"]) { Judgment = "exact" });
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
