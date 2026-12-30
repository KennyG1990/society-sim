#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>
/// A need is worth what is missing when somebody leaves (#422). It used to be what is missing on arrival, so the same bed
/// looked better the farther away it was, and people walked back and forth between two of them.
/// </summary>
internal static class NearerFirstContract
{
    private static int cases;

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static void Check(string root)
    {
        cases = 0;
        SameBedNextDoor(root);
        NearerOfTwo(root);
        FarButBetter(root);
        PairOfActions(root);
        LongActivity(root);
        ChangesOnTheWay(root);
        QuickFirst(root);
        GoalInTwoSteps(root);
        OnlyWhatItHelps(root);
        NotTiredEnough(root);
        HardlyWorthIt(root);
        FreeTime(root);
        PossibleOnArrival(root);
        Packets(root);
        ReasonForStep(root);
        NearerWorkshop(root);
        LessToWalk(root);
        OfferedByHost(root);
        Town(root);
        Console.WriteLine($"PASS: NearerFirst (#422) of equal options the nearer one wins in {cases} worlds for actions, pairs and long activities, a better one far away still wins, and nobody walks up and down.");
    }

    private static EngineSession Open(string root, string name, bool mood = false) =>
        EngineSession.Connect(new(1, "near", ["actorIds", "opportunities", "actionOutcomes", "witnesses"],
                ["identity", "memory", "retrieval", "behavior", "deliberation", .. mood ? new[] { "affect" } : []]) { Judgment = "exact" },
            Path.Combine(root, $"near-{name}-{Guid.NewGuid():N}.sim"));

    /// <summary>
    /// Home and the places around it, each with one road of the given length. Every place has something to look at once,
    /// so the person has seen them all before the needs start to count.
    /// </summary>
    private static void Map(EngineSession game, string[] atHome, params (string Site, int Road, string[] Targets)[] places) =>
        Map(game, atHome, "sim", places);

    private static void Map(EngineSession game, string[] atHome, string execution, params (string Site, int Road, string[] Targets)[] places)
    {
        game.DefineNeed(new("look", 100, 0, 4));
        game.DefineResource(new("view", 100));
        game.DefineAction(new("watch", 1, "view", 1, 1, [new("look", (99 + places.Length) / places.Length)]));
        foreach (var p in places) game.SupplyTarget(new($"view-{p.Site}", "view", 1, 1));
        game.SetupAutonomy(new([new("home", [.. places.Select(p => p.Site)], atHome),
            .. places.Select(p => new Site(p.Site, ["home"], [$"view-{p.Site}", .. p.Targets]))], Retention: 100_000, Execution: execution) { AttributeCauses = true });
        int revision = 0;
        foreach (var p in places.Where(p => p.Road > 1))
        {
            game.ReviseHabitat(new(++revision, "connect", "home", p.Site, p.Road));
            game.ReviseHabitat(new(++revision, "connect", p.Site, "home", p.Road));
        }
    }

    private static void Person(EngineSession game, params (string Need, int Level)[] needs)
    {
        game.BindActor(new("p", "p", "person", Capabilities: ["witness"]));
        game.AddNeed(new("p", "look", 0));
        foreach (var (need, level) in needs) game.AddNeed(new("p", need, level));
        game.EnrollActor(new("p", "home"));
    }

    private static int Level(EngineSession game, string need) =>
        game.ReadBehavior(new(ActorId: "p")).Levels!.Single(l => l.NeedId == need).Level;

    private static Mind Mind(EngineSession game) => game.ReadAutonomy(new("p")).Actor!;

    private static List<LifeEvent> To(EngineSession game, long tick, ref long batch)
    {
        var all = new List<LifeEvent>();
        AdvanceResult step;
        do
        {
            step = game.AdvanceAutonomy(new(tick, 64, ++batch));
            all.AddRange(step.Events);
            // Orders need a host that carries out every step. This one does all of them as planned.
            foreach (var mind in step.Waiting == 0 ? [] : step.Events.Select(e => e.ActorId).Append("p").Distinct().Select(who => game.ReadAutonomy(new(who)).Actor!).Where(m => m.Waiting))
                game.RespondAutonomy(new(mind.Profile.ActorId, mind.Step!.Token, true)
                {
                    Work = mind.Step.Work is { } work ? new(work.OrderId, work.SubjectId, work.Quantity, work.Output, mind.Place, "guild", null) : null
                });
        } while (!step.CaughtUp);
        return all;
    }

    /// <summary>Runs until the person has seen every place and is home again.</summary>
    private static long Seen(EngineSession game, int places, ref long batch)
    {
        for (long t = 1; t <= 400; t++)
        {
            To(game, t, ref batch);
            var mind = Mind(game);
            if (mind.Place == "home" && mind.Step == null && mind.Sightings.Length == places + 1 && Level(game, "look") == 100) return t;
        }
        throw new Exception($"Setup: the person never saw every place and went home: {Mind(game)} {Level(game, "look")}.");
    }

    private static void SameBedNextDoor(string root)
    {
        foreach (int road in new[] { 1, 3, 9 })
            foreach (int capacity in new[] { 100, 1000 })
                foreach (int decay in new[] { 1, 4 })
                    foreach (int weight in new[] { 1, 5 })
                    {
                        using var game = Open(root, "bed");
                        game.DefineNeed(new("rest", capacity * decay, decay, weight));
                        game.DefineResource(new("bed", 100_000));
                        game.DefineAction(new("sleep", 1, "bed", 1, 8, [new("rest", capacity * decay * 9 / 10)]));
                        game.SupplyTarget(new("bed-home", "bed", 90_000, 1));
                        game.SupplyTarget(new("bed-there", "bed", 90_000, 1));
                        Map(game, ["bed-home"], ("there", road, ["bed-there"]));
                        Person(game, ("rest", capacity * decay));
                        long batch = 0, from = Seen(game, 1, ref batch);
                        string world = $"road {road}, capacity {capacity * decay}, decay {decay}, weight {weight}";
                        int slept = 0;
                        for (long t = from + 1; t <= from + capacity * 3; t += 5)
                        {
                            foreach (var e in To(game, t, ref batch))
                            {
                                Require(e.Kind != "arrived", $"With a bed at home nobody has to walk to the same bed ({world}), tick {e.Tick}.");
                                if (e.Kind == "act") slept++;
                            }
                            Require(Level(game, "rest") > 0, $"Nobody gets exhausted next to a bed ({world}), tick {t}.");
                        }
                        Require(slept >= 3, $"Setup: slept only {slept} times ({world}).");
                        cases++;
                    }
    }

    private static void NearerOfTwo(string root)
    {
        // The names are in the wrong order, so a tie wouldn't pick the near one by accident.
        using var game = Open(root, "two");
        game.DefineNeed(new("rest", 100, 1, 3));
        game.DefineResource(new("bed", 100_000));
        game.DefineAction(new("sleep", 1, "bed", 1, 8, [new("rest", 90)]));
        game.SupplyTarget(new("bed-1", "bed", 90_000, 1));
        game.SupplyTarget(new("bed-2", "bed", 90_000, 1));
        Map(game, [], ("a-far", 7, ["bed-1"]), ("b-near", 4, ["bed-2"]));
        Person(game, ("rest", 100));
        long batch = 0, from = Seen(game, 2, ref batch);
        var events = To(game, from + 200, ref batch);
        Require(events.First(e => e.Kind == "act").SiteId == "b-near", $"Of two equal beds the nearer one wins, not {events.First(e => e.Kind == "act").SiteId}.");
        Require(events.All(e => e.SiteId != "a-far"), $"Nobody sets off for the farther one, tick {events.FirstOrDefault(e => e.SiteId == "a-far")?.Tick}.");
    }

    private static void FarButBetter(string root)
    {
        using var game = Open(root, "better");
        game.DefineNeed(new("rest", 100, 1, 3));
        game.DefineResource(new("chair", 100_000));
        game.DefineResource(new("bed", 100_000));
        game.DefineAction(new("doze", 1, "chair", 1, 2, [new("rest", 10)]));
        game.DefineAction(new("sleep", 1, "bed", 1, 8, [new("rest", 90)]));
        game.SupplyTarget(new("chair-home", "chair", 90_000, 1));
        game.SupplyTarget(new("bed-far", "bed", 90_000, 1));
        Map(game, ["chair-home"], ("far", 6, ["bed-far"]));
        Person(game, ("rest", 100));
        long batch = 0, from = Seen(game, 1, ref batch);
        var first = To(game, from + 100, ref batch).First(e => e.Kind == "act");
        Require(first.SiteId == "far" && first.Step!.ActionId == "sleep", $"A bed six ticks away beats a chair at home, not {first.Step!.ActionId}.");
    }

    private static void PairOfActions(string root)
    {
        // A meal costs all coins and the person has none. Earning is no use on its own, so only the pair helps, and only
        // if it brings in enough.
        foreach (int road in new[] { 1, 4 })
            foreach (bool enough in new[] { true, false })
            {
                using var game = Open(root, "pair");
                game.DefineNeed(new("food", 100, 1, 6));
                game.DefineNeed(new("coin", 40, 0, 1));
                game.DefineResource(new("till", 100_000));
                game.DefineResource(new("meal", 100_000));
                game.DefineAction(new("earn", 1, "till", 1, 3, [new("coin", enough ? 40 : 30)]) { Cost = 2000 });
                game.DefineAction(new("eat", 1, "meal", 1, 2, [new("food", 20), new("coin", -40)]));
                game.DefineResource(new("hall", 1));
                game.DefineAction(new("meet", 1, "hall", 1, 1, [new("coin", 1)]));
                foreach (string at in new[] { "home", "there" })
                {
                    game.SupplyTarget(new($"till-{at}", "till", 90_000, 1));
                    game.SupplyTarget(new($"meal-{at}", "meal", 90_000, 1));
                }
                Map(game, ["till-home", "meal-home"], ("there", road, ["till-there", "meal-there"]));
                Person(game, ("food", 100), ("coin", 0));
                // Decisions are written down for people with a commitment. This one is a long time off.
                game.SetCommitment(new("p", "later", "guild", 1, "meet", 5000, 5010, 1));
                long batch = 0, from = Seen(game, 1, ref batch), value = 0, missing = 0;
                var events = new List<LifeEvent>();
                for (long t = from + 1; t <= from + 90; t++)
                {
                    var now = To(game, t, ref batch);
                    if (missing == 0 && now.Any(e => e.Kind == "act")) (value, missing) = (Mind(game).Choice!.Value ?? 0, 100 - Level(game, "food"));
                    events.AddRange(now);
                }
                Require(events.All(e => e.Kind != "arrived"), $"With work and food at home nobody walks {road} ticks for the same pair, tick {events.FirstOrDefault(e => e.Kind == "arrived")?.Tick}.");
                string[] acts = [.. events.Where(e => e.Kind == "act").Select(e => e.Step!.ActionId!)];
                Require(enough ? acts.Length >= 4 && acts[0] == "earn" && acts[1] == "eat" : acts.Length == 0,
                    $"The person {(enough ? "earns and then eats" : "doesn't earn too little for a meal")}: {string.Join(", ", acts)}.");
                Require(!enough || value == 6 * (missing * missing - Math.Max(0, missing - 20) * Math.Max(0, missing - 20)) - 2000,
                    $"With {missing} missing the pair is worth what it gives back of that, not {value}.");
                cases++;
            }
    }

    private static void LongActivity(string root)
    {
        foreach (int road in new[] { 1, 5, 9 })
            foreach (int interval in new[] { 1, 3 })
            {
                using var game = Open(root, "long");
                game.DefineNeed(new("rest", 100, 1, 3));
                Map(game, [], ("there", road, []));
                // The name of the far one comes first, so a tie wouldn't help.
                game.DefineSustainedActivity(new("a-lie", 1, "there", interval, 1, 30, [new("rest", 5)], StopThreshold: 95));
                game.DefineSustainedActivity(new("b-lie", 1, "home", interval, 1, 30, [new("rest", 5)], StopThreshold: 95));
                Person(game, ("rest", 100));
                long batch = 0, from = Seen(game, 1, ref batch);
                var events = To(game, from + 90, ref batch);
                var start = events.FirstOrDefault(e => e.Kind == "sustainedStart") ?? throw new Exception("Setup: the person never lies down.");
                Require(start.SiteId == "home" && events.All(e => e.Kind != "arrived" || e.Tick > start.Tick),
                    $"Nobody walks {road} ticks to rest the same way as at home, but {start.SiteId} at tick {start.Tick}.");
                cases++;
            }

        // Only the far place has a bed, and there is time for ten units.
        using var one = Open(root, "far");
        one.DefineNeed(new("rest", 100, 1, 3));
        Map(one, [], ("there", 5, []));
        one.DefineSustainedActivity(new("lie", 1, "there", 1, 1, 2, [new("rest", 5)], StopThreshold: 95));
        Person(one, ("rest", 100));
        long count = 0, tick = Seen(one, 1, ref count);
        while (Mind(one).Step == null && tick < 60) To(one, ++tick, ref count);
        long missing = 100 - Level(one, "rest");
        Require(Mind(one).Step?.Destination == "there" && Mind(one).Choice!.Value == 3 * (missing * missing - (missing - 10) * (missing - 10)) - 5,
            $"With {missing} missing, ten units of rest five ticks away are worth what they give back of that, not {Mind(one).Choice}.");
    }

    private static void ChangesOnTheWay(string root)
    {
        // The same thing to do at home and next door. On the way there, stress wears off, a dislike ends or the deadline of a goal
        // comes closer. None of that makes the other place any better.
        foreach (string what in new[] { "stress", "dislike", "goal", "goal and dislike", "long and dislike", "pair and dislike" })
            foreach (int road in new[] { 1, 3 })
                foreach (int decay in new[] { 1, 4 })
                {
                    using var game = Open(root, what.Replace(' ', '-'), mood: what == "stress");
                    bool dislike = what.EndsWith("dislike"), pair = what.StartsWith("pair"), lies = what.StartsWith("long");
                    game.DefineNeed(new("rest", 100, decay, 3));
                    game.DefineNeed(new("coin", 40, 0, 1));
                    game.DefineResource(new("bed", 100_000));
                    game.DefineResource(new("till", 100_000));
                    game.DefineAction(new("sleep", 1, "bed", 1, 8, pair ? [new("rest", 90), new("coin", -40)] : [new("rest", 90)]) { Family = "comfort" });
                    if (pair) game.DefineAction(new("earn", 1, "till", 1, 1, [new("coin", 40)]) { Family = "comfort", Cost = 2_000 });
                    foreach (string at in new[] { "home", "there" })
                    {
                        game.SupplyTarget(new($"bed-{at}", "bed", 90_000, 1));
                        game.SupplyTarget(new($"till-{at}", "till", 90_000, 1));
                    }
                    Map(game, lies ? [] : ["bed-home", "till-home"], ("there", road, lies ? [] : ["bed-there", "till-there"]));
                    if (lies)
                        foreach (var (name, at) in new[] { ("a-lie", "there"), ("b-lie", "home") })
                            game.DefineSustainedActivity(new(name, 1, at, 1, 1, 8, [new("rest", 9)], StopThreshold: 95) { Family = "comfort" });
                    Person(game);
                    long batch = 0, from = Seen(game, 1, ref batch);
                    game.AddNeed(new("p", "rest", 90));
                    if (pair) game.AddNeed(new("p", "coin", 0));
                    if (what.StartsWith("goal")) Require(game.SetAmbition(new("p", "rest", 1, from + 10_000)), "Setup: a goal.");
                    int slept = 0, times = 0;
                    for (long t = from; t <= from + 150; t++)
                    {
                        if (what == "stress" && t % 10 == 0)
                        {
                            game.Observe(new($"bad-{t}", t, "The roof leaks.", ["p"]));
                            game.RecordAffect(new($"stress-{t}", t, "p", "hardship", $"bad-{t}", Intensity: 3));
                        }
                        if (dislike)
                            Require(game.SetInclination(new("p", "comfort", -60, ++times, t, "profile", Until: t + 3)), "Setup: a dislike.");
                        foreach (var e in To(game, t + 1, ref batch))
                        {
                            Require(e.Kind != "arrived", $"With a bed at home nobody has to walk to the same bed ({what}, road {road}, decay {decay}), tick {e.Tick - from}.");
                            if (e.Kind is "act" or "sustainedStart") slept++;
                        }
                    }
                    // The game would have to say when a person has lain down, so they do that only once here.
                    Require(slept >= (lies ? 1 : 2), $"Setup: slept only {slept} times ({what}, road {road}, decay {decay}).");
                    cases++;
                }
    }

    private static void QuickFirst(string root)
    {
        // Both jobs pay for a night's sleep, and the quick one costs a little less. They dislike sleeping for two more ticks,
        // so only after the slow job would that be over.
        using var game = Open(root, "quick");
        game.DefineNeed(new("rest", 100, 1, 3));
        game.DefineNeed(new("coin", 40, 0, 1));
        foreach (string thing in new[] { "field", "till", "bed" })
        {
            game.DefineResource(new(thing, 100_000));
            game.SupplyTarget(new(thing + "-home", thing, 90_000, 1));
        }
        game.DefineAction(new("dig", 1, "field", 1, 4, [new("coin", 40)]) { Cost = 1_001 });
        game.DefineAction(new("sell", 1, "till", 1, 1, [new("coin", 40)]) { Cost = 1_000 });
        game.DefineAction(new("sleep", 1, "bed", 1, 8, [new("rest", 90), new("coin", -40)]) { Family = "comfort" });
        Map(game, ["field-home", "till-home", "bed-home"], ("there", 1, []));
        Person(game);
        long batch = 0, tick = Seen(game, 1, ref batch), end = tick + 60;
        game.AddNeed(new("p", "rest", 74));
        game.AddNeed(new("p", "coin", 0));
        // Both can be over by the end of a tick, so it goes by what they did.
        var did = new List<LifeEvent>();
        for (int times = 0; did.All(e => e.Step?.ActionId == null) && tick < end;)
        {
            game.SetInclination(new("p", "comfort", -60, ++times, tick, "profile", Until: tick + 3));
            did.AddRange(To(game, ++tick, ref batch));
        }
        Require(did.FirstOrDefault(e => e.Step?.ActionId != null)?.Step!.ActionId == "sell", $"Of two jobs the cheaper one wins, also when the slow one would outlast a dislike: {string.Join(" ", did.Select(e => $"{e.Kind} {e.Step?.ActionId}@{e.Tick}"))}.");
        cases++;
    }

    private static void GoalInTwoSteps(string root)
    {
        // Washing gives a little rest and what it takes to sleep well. Together they give back 70.
        using var game = Open(root, "steps");
        game.DefineNeed(new("rest", 200, 1, 3));
        game.DefineNeed(new("clean", 40, 0, 1));
        foreach (string thing in new[] { "tub", "bed" })
        {
            game.DefineResource(new(thing, 100_000));
            game.SupplyTarget(new(thing + "-home", thing, 90_000, 1));
        }
        game.DefineAction(new("wash", 1, "tub", 1, 5, [new("rest", 10), new("clean", 40)]));
        game.DefineAction(new("sleep", 1, "bed", 1, 2, [new("rest", 60), new("clean", -40)]));
        Map(game, ["tub-home", "bed-home"], ("there", 1, []));
        Person(game);
        long batch = 0, from = Seen(game, 1, ref batch);
        game.AddNeed(new("p", "rest", 100));
        game.AddNeed(new("p", "clean", 0));
        Require(game.SetAmbition(new("p", "rest", 1, from + 10_000)), "Setup: a goal.");
        // They decide right away, so what counts is what's missing now.
        long missing = 200 - Level(game, "rest");
        To(game, from + 1, ref batch);
        Require(Mind(game).Step?.ActionId == "wash" && Mind(game).Search!.Value == 2 * 3 * (missing * missing - (missing - 70) * (missing - 70)),
            $"With {missing} missing, washing and sleeping are worth what both give back of that, not {Mind(game).Search}, {Mind(game).Step}.");
        cases++;
    }

    private static void OnlyWhatItHelps(string root)
    {
        // The bench gives back rest and joy, but nobody starts there for joy once they have 60. On the way joy would drop below that.
        // They miss joy most, so while the bench doesn't help with it they look at the cave they haven't seen.
        int cave = 0, bench = 0;
        for (int start = 50; start <= 82; start += 2)
        {
            using var game = Open(root, "helps");
            game.DefineNeed(new("rest", 100, 0, 1));
            game.DefineNeed(new("joy", 100, 1, 50));
            Map(game, [], ("there", 9, []));
            game.DefineSustainedActivity(new("sit", 1, "there", 1, 1, 1, [new("rest", 1), new("joy", 1)], StopThreshold: 60));
            Person(game);
            long batch = 0, tick = Seen(game, 1, ref batch), end = tick + 40;
            // The road to the bench took two changes.
            Require(game.ReviseHabitat(new(3, "add", "cave")) && game.ReviseHabitat(new(4, "connect", "home", "cave")) && game.ReviseHabitat(new(5, "connect", "cave", "home")), "Setup: a cave.");
            game.AddNeed(new("p", "rest", 50));
            game.AddNeed(new("p", "joy", start));
            // It's next door, so they can be back by the end of the tick. What counts is where they went first, and how much joy they had then.
            int joy; LifeEvent? went;
            do { joy = Level(game, "joy"); went = To(game, ++tick, ref batch).Find(e => e.Step?.Destination != null); } while (went == null && tick < end);
            bool looks = joy is >= 60 and < 75;
            Require(went?.Step!.Destination == (looks ? "cave" : "there"), $"With {joy} joy they {(looks ? "don't count on the bench for it" : "go to the bench")}: {went}.");
            if (looks) cave++; else bench++;
            cases++;
        }
        Require(cave >= 3 && bench >= 3, $"Setup: {cave} times to the cave and {bench} times to the bench.");
    }

    private static void NearerWorkshop(string root)
    {
        // Two workshops for the same order. The worker dislikes the work until about when they could be at the farther one.
        foreach (int road in new[] { 1, 2, 5 })
            foreach (int longer in new[] { 0, 1, 2, 3 })
            {
                using var game = Open(root, "order");
                Map(game, [], "host", ("a-far", road + 1, []), ("b-near", road, []));
                game.DefineProcedure(new("make", 1, [new("form", "raw", "done", 2, Tool: "kiln") { Family = "craft" }]));
                Person(game);
                long batch = 0, from = Seen(game, 2, ref batch);
                foreach (string site in new[] { "home", "a-far", "b-near" })
                    Require(game.ReportFacility(new("p", site, "guild", 1, from, true, true, site == "home" ? [] : ["kiln"])), "Setup: a workshop.");
                Require(game.OpenOrder(new("o", "p", "pot", 1, "raw", "make", 1, "done", "home", "guild", from + 60)), "Setup: an order.");
                var places = new List<string> { "home" };
                for (long t = from; t < from + 60 && game.OrderStatus(new("o")).Status != "delivered"; t++)
                {
                    Require(game.SetInclination(new("p", "craft", -100, (int)(t - from) + 1, t, "profile", Until: t + road + longer)), "Setup: a dislike.");
                    To(game, t + 1, ref batch);
                    if (Mind(game).Place != places[^1]) places.Add(Mind(game).Place);
                }
                Require(places.SequenceEqual(["home", "b-near", "home"]) && game.OrderStatus(new("o")).Status == "delivered",
                    $"The order is made in the nearer workshop and brought home (road {road}, disliked for {road + longer}): {string.Join(", ", places)}, {game.OrderStatus(new("o")).Status}.");
                cases++;
            }
    }

    private static void LessToWalk(string root)
    {
        // Somebody has to earn a meal first. If they dislike the meal, that presses all plans for it down to the lowest value there is.
        // The job next door is reached first, and from there it's three ticks to the meal.
        foreach (var (what, price, there, far, goes, value, disliked) in new[]
        {
            // The same job where the meal is: two ticks to walk instead of four.
            ("both", 795, new[] { "till-there", "meal-there" }, Array.Empty<string>(), "there", 3, 1),
            // Job and meal in one place, but five ticks away. The value is that of the second decision, next door.
            ("far", 793, ["meal-there"], ["till-far", "meal-far"], "near", 4, 2),
            // A worse job where the meal is. Less to walk doesn't make up for it.
            ("worse", 700, ["hand-there", "meal-there"], [], "near", 97, 0)
        })
            foreach (int dislike in what == "worse" ? new[] { 0 } : [0, -100])
            {
                using var game = Open(root, "walk");
                game.DefineNeed(new("food", 100, 0, 1));
                game.DefineNeed(new("coin", 40, 0, 1));
                foreach (string thing in new[] { "till", "meal", "hand" }) game.DefineResource(new(thing, 200_000));
                foreach (string thing in (string[])["till-near", .. there, .. far]) game.SupplyTarget(new(thing, thing[..4], 90_000, 1));
                game.DefineAction(new("earn", 1, "till", 1, 1, [new("coin", 40)]) { Cost = 1700 });
                game.DefineAction(new("beg", 1, "hand", 1, 1, [new("coin", 40)]) { Cost = 1750 });
                game.DefineAction(new("eat", 1, "meal", 1, 1, [new("food", 50), new("coin", -40)]) { Family = "meal", Cost = price });
                Map(game, [], ("near", 1, ["till-near"]), ("there", 2, there), ("far", 5, far));
                Person(game);
                long batch = 0, tick = Seen(game, 3, ref batch), end = tick + 20;
                game.AddNeed(new("p", "food", 50));
                game.AddNeed(new("p", "coin", 0));
                // Decisions are written down for people with a commitment. This one is a long time off.
                game.SetCommitment(new("p", "later", "guild", 1, "watch", 5000, 5010, 1));
                if (dislike != 0) game.SetInclination(new("p", "meal", dislike, 1, tick, "profile"));
                while (Mind(game).Step == null && tick < end) To(game, ++tick, ref batch);
                var mind = Mind(game);
                Require(mind.Step?.Destination == goes && mind.Choice!.Value == (dislike == 0 ? value : disliked),
                    $"Of plans worth the same the one with less to walk wins ({what}, dislike {dislike}): {mind.Step}, {mind.Choice}.");
                cases++;
            }
    }

    private static void NotTiredEnough(string root)
    {
        // People here want rest below 75, but a place to lie down only takes them below 60. Someone who isn't tired enough
        // for the place at home doesn't set off for the same place far away, although they'd be tired enough on arrival.
        foreach (int road in new[] { 1, 5, 9 })
        {
            using var game = Open(root, "tired");
            game.DefineNeed(new("rest", 100, 1, 3));
            Map(game, [], ("there", road, []));
            game.DefineSustainedActivity(new("a-lie", 1, "there", 1, 1, 30, [new("rest", 5)], StopThreshold: 60));
            game.DefineSustainedActivity(new("b-lie", 1, "home", 1, 1, 30, [new("rest", 5)], StopThreshold: 60));
            Person(game);
            long batch = 0, from = Seen(game, 1, ref batch);
            game.AddNeed(new("p", "rest", 80));
            var events = To(game, from + 60, ref batch);
            var start = events.FirstOrDefault(e => e.Kind == "sustainedStart") ?? throw new Exception("Setup: the person never lies down.");
            Require(start.SiteId == "home" && events.All(e => e.Kind != "arrived"), $"Nobody walks {road} ticks for a place they have at home: {string.Join(", ", events.Select(e => $"{e.Tick - from} {e.Kind} {e.SiteId}"))}.");
            cases++;
        }
    }

    private static void HardlyWorthIt(string root)
    {
        // Thirty are missing and lying down gives back one, so that's worth 59. Both roads cost more. The nearer place still comes first.
        using var game = Open(root, "hardly");
        game.DefineNeed(new("rest", 100, 0, 1));
        Map(game, [], ("a-far", 70, []), ("b-near", 60, []));
        foreach (string place in new[] { "a-far", "b-near" })
            game.DefineSustainedActivity(new("lie-" + place, 1, place, 1, 1, 1, [new("rest", 1)], StopThreshold: 95));
        Person(game);
        long batch = 0, from = Seen(game, 2, ref batch);
        game.AddNeed(new("p", "rest", 70));
        var first = To(game, from + 90, ref batch).First(e => e.Step != null);
        Require(first.Step!.Destination == "b-near", $"Of two places that are hardly worth the way the nearer one wins, not {first.Step.Destination}.");
        cases++;
    }

    private static void FreeTime(string root)
    {
        // The same bench at home and next door. What it gives back grows by more on the way than the way costs.
        foreach (int road in new[] { 1, 2 })
        {
            using var game = Open(root, "free");
            game.DefineNeed(new("rest", 1000, 10, 100));
            game.DefineResource(new("bench", 100_000));
            game.DefineAction(new("sit", 1, "bench", 1, 1, [new("rest", 200)]) { Discretionary = true });
            game.SupplyTarget(new("bench-home", "bench", 90_000, 1));
            game.SupplyTarget(new("bench-there", "bench", 90_000, 1));
            Map(game, ["bench-home"], ("there", road, ["bench-there"]));
            game.BindActor(new("p", "p", "person"));
            game.AddNeed(new("p", "look", 0));
            game.EnrollActor(new("p", "home") { Discretionary = new(true, Cooldown: 1, SocialWeight: 0, GatheringWeight: 0, SelfMaintenanceWeight: 1) });
            long batch = 0, from = Seen(game, 1, ref batch);
            game.AddNeed(new("p", "rest", 1000));
            var events = To(game, from + 20, ref batch);
            Require(events.Count(e => e.Kind == "act") >= 2 && events.All(e => e.Kind != "arrived"),
                $"In their free time nobody walks {road} ticks to the same bench: {string.Join(", ", events.Select(e => $"{e.Tick - from} {e.Kind} {e.SiteId}"))}.");
            cases++;
        }
    }

    /// <summary>Running takes 341 energy, which falls by one per tick and never comes back.</summary>
    private static EngineSession Track(string root, int road, out long batch, out long from)
    {
        var game = Open(root, "track");
        game.DefineNeed(new("fun", 1000, 5, 5));
        game.DefineNeed(new("energy", 400, 1, 1));
        game.DefineResource(new("track", 100_000));
        game.DefineAction(new("run", 1, "track", 1, 2, [new("fun", 900), new("energy", -341)]));
        game.SupplyTarget(new("track-there", "track", 90_000, 1));
        Map(game, [], ("there", road, ["track-there"]));
        Person(game, ("fun", 1000), ("energy", 400));
        batch = 0;
        from = Seen(game, 1, ref batch);
        return game;
    }

    private static void PossibleOnArrival(string root)
    {
        // At tick 51 fun is below three quarters and energy is 349. After six ticks on the road and two of running it is 341.
        // After seven on the road there is enough to start running, but not to finish. After twelve there isn't even that,
        // although there was when the person left.
        foreach (var (road, possible) in new[] { (6, true), (7, false), (12, false) })
        {
            using var game = Track(root, road, out long batch, out long from);
            Require(from < 50, $"Setup: seen everything at tick {from}.");
            var events = To(game, 50, ref batch);
            Require(events.All(e => e.Kind == "idle") && Level(game, "energy") == 350, $"Setup: nothing happens before the person wants to run, energy {Level(game, "energy")}, {string.Join(", ", events.Select(e => $"{e.Tick} {e.Kind} {e.SiteId} {e.Step?.ActionId}"))}.");
            events = To(game, 75, ref batch);
            Require(events.Any(e => e.Kind == "act") == possible, $"Running after {road} ticks on the road is {(possible ? "" : "not ")}possible: {string.Join(", ", events.Select(e => $"{e.Tick} {e.Kind} {e.SiteId}"))}.");
            Require(possible || events.All(e => e.Kind != "arrived"), "Nobody walks to something they can't do when they get there.");
        }
    }

    private static void Packets(string root)
    {
        using (var game = Open(root, "packet"))
        {
            game.DefineNeed(new("rest", 100, 1, 3));
            game.DefineResource(new("bed", 100_000));
            game.DefineAction(new("sleep", 1, "bed", 1, 8, [new("rest", 90)]));
            game.SupplyTarget(new("bed-1", "bed", 90_000, 1));
            game.SupplyTarget(new("bed-2", "bed", 90_000, 1));
            Map(game, ["bed-2"], ("there", 5, ["bed-1"]));
            Person(game, ("rest", 100));
            long batch = 0, from = Seen(game, 1, ref batch);
            var offered = game.PrepareDecision(new("p", from)).LegalMoves;
            long missing = 100 - Level(game, "rest"), worth = 3 * missing * missing;
            Require(missing is > 0 and < 90, "Setup: one night has to be enough.");
            Require(offered.Length == 2 && offered[0].TargetId == "bed-2" && offered[1].TargetId == "bed-1", "The packet lists the nearer bed first.");
            Require(offered[0].DeterministicScore - offered[1].DeterministicScore == 5, "Five ticks of road cost five points, nothing else differs.");
            Require(worth == offered[0].DeterministicScore, $"A bed is worth what is missing now, {worth}, not {offered[0].DeterministicScore}.");
        }
        foreach (var (road, possible) in new[] { (6, true), (8, false), (12, false) })
        {
            using var game = Track(root, road, out long batch, out _);
            To(game, 50, ref batch);
            Require(game.PrepareDecision(new("p", 50)).LegalMoves.Any(c => c.ActionId == "run") == possible,
                $"The packet {(possible ? "offers" : "doesn't offer")} running {road} ticks away.");
        }
    }

    private static void ReasonForStep(string root)
    {
        // Soup gives food and warmth. When the person leaves more food is missing. On arrival it would be warmth.
        using var game = Open(root, "reason");
        game.DefineNeed(new("food", 200, 0, 2));
        game.DefineNeed(new("warmth", 200, 2, 2));
        game.DefineResource(new("soup", 100_000));
        game.DefineAction(new("eat", 1, "soup", 1, 2, [new("food", 80), new("warmth", 80)]));
        game.SupplyTarget(new("soup-there", "soup", 90_000, 1));
        Map(game, [], ("there", 9, ["soup-there"]));
        Person(game, ("food", 200), ("warmth", 200));
        long batch = 0, from = Seen(game, 1, ref batch);
        game.ReportNeedDelta(new("near", "hungry", "p", "food", -55, from, "test", "hungry"));
        To(game, from + 1, ref batch);
        var step = Mind(game).Step;
        int warmth = Level(game, "warmth");
        Require(step is { Purpose: "seek", Destination: "there" }, "Setup: the person has to leave home for the soup.");
        Require(warmth > 145 && warmth - 2 * 9 < 145, $"Setup: warmth {warmth} has to be higher than food now, but not on arrival.");
        var cause = step!.Attribution!.Causes[0];
        Require(cause.ReferenceId == "food" && cause.Weight == 2 * 55 * 55, $"They leave for the food, worth what is missing now, not for {cause.ReferenceId} with {cause.Weight}.");
    }

    private static void OfferedByHost(string root)
    {
        // Here the host says what an option costs. That isn't time, so it doesn't change how much is missing.
        using var game = Open(root, "host");
        game.DefineNeed(new("rest", 100, 1, 3));
        game.DefineResource(new("bed", 100_000));
        game.DefineAction(new("sleep", 1, "bed", 1, 8, [new("rest", 90)]) { Cost = 2 });
        game.SupplyTarget(new("bed-1", "bed", 90_000, 1));
        game.BindActor(new("p", "p", "person"));
        game.AddNeed(new("p", "rest", 100));
        var chosen = game.ChooseAction(new("p", 1, 40, [new("bed-1", 25)]));
        Require(chosen.Intent?.Score == 3 * 40 * 40 - 2 - 25, $"An offer at cost 25 is worth 4773, not {chosen.Intent?.Score}.");
    }

    private static void Town(string root)
    {
        using var game = Open(root, "town");
        string[] needs = ["food", "fun", "rest"];
        for (int i = 0; i < needs.Length; i++)
        {
            string need = needs[i];
            game.DefineNeed(new(need, 100, 1 + i % 2, 2));
            game.DefineResource(new(need, 1_000_000));
            game.DefineAction(new($"get-{need}", 1, need, 1, 3 + 3 * i, [new(need, 60 + 15 * i)]));
        }
        foreach (string target in new[] { "food-inn", "food-market", "fun-inn", "fun-park", "rest-inn", "rest-h0", "rest-h1", "rest-h2" })
            game.SupplyTarget(new(target, target.Split('-')[0], 900_000, 1));
        game.SetupAutonomy(new([
            new("square", ["h0", "h1", "h2", "inn", "market", "park"], []),
            new("h0", ["square"], ["rest-h0"]), new("h1", ["square"], ["rest-h1"]), new("h2", ["square"], ["rest-h2"]),
            new("inn", ["square"], ["food-inn", "fun-inn", "rest-inn"]), new("market", ["square"], ["food-market"]), new("park", ["square"], ["fun-park"])],
            Retention: 100_000));
        for (int i = 0; i < 12; i++)
        {
            string who = $"p{i:D2}";
            game.BindActor(new(who, who, "person"));
            foreach (string need in needs) game.AddNeed(new(who, need, 40 + (i * 17 + need.Length * 23) % 60));
            game.EnrollActor(new(who, $"h{i % 3}"));
        }
        long batch = 0;
        var trail = new Dictionary<string, List<string>>();
        foreach (var e in To(game, 1500, ref batch))
        {
            if (!trail.TryGetValue(e.ActorId, out var list)) trail[e.ActorId] = list = [];
            if (e.Kind == "arrived") list.Add(e.SiteId);
            else if (e.Kind == "act") list.Add("*");
        }
        Require(trail.Count == 12 && trail.Values.All(t => t.Count(x => x == "*") > 50), "Setup: everybody has to be busy.");
        foreach (var (who, steps) in trail)
            for (int i = 3; i < steps.Count; i++)
                Require(steps[i] == "*" || steps[i - 1] == "*" || steps[i] != steps[i - 2] || steps[i - 1] != steps[i - 3],
                    $"{who} walks up and down between {steps[i - 1]} and {steps[i]} without doing anything.");
    }
}
