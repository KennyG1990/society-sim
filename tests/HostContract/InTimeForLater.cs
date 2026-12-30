#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SocietySim.Hosting;

/// <summary>
/// Someone who looks for a place, is hungry or just goes home never misses a commitment that is worth more and opens later
/// (#382, #425). The roads there and back can differ, they may know the place only from directions, and there can be
/// several such commitments.
/// </summary>
internal static partial class InTimeForLaterContract
{
    private const string Me = "w0";

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static HostManifest Manifest(bool social = false, bool ponders = false) =>
        new(1, "later", ["actorIds", "opportunities", "actionOutcomes", .. social ? new[] { "witnesses" } : []],
            ["identity", "behavior", .. social ? new[] { "social" } : [], .. ponders ? new[] { "deliberation" } : []]) { Judgment = "exact" };

    /// <summary>
    /// A small map. "a-b:3" is a road of three ticks both ways, "a>b:3" one way. Every place x has a sign to look at (see-x)
    /// and a desk to work at (desk-x), and work takes two ticks. They have all the pay they need, so they only work if it's a job.
    /// </summary>
    private sealed class Land : IDisposable
    {
        internal EngineSession Game { get; private set; }
        internal readonly List<LifeEvent> Log = [];
        /// <summary>Where they said they'd wait for their order, after every call.</summary>
        internal readonly HashSet<string?> Notes = [];
        private readonly bool host;
        /// <summary>In host execution: nothing they do works out.</summary>
        internal bool Fails;
        /// <summary>In host execution: the one thing that never works out.</summary>
        internal string? Refuses;
        /// <summary>In host execution: how many ticks later than planned they arrive.</summary>
        internal int Late;

        internal Land(string slot, string roads, string execution = "sim", bool social = false, bool learnsRoutes = false, string? twoDesks = null, int pay = 100, int retention = 5_000, bool ponders = false, string bench = "shift", bool allDesks = false, string? encoding = null, bool regions = false, int meal = 1)
        {
            host = execution == "host";
            var ways = roads.Split(' ').SelectMany(road =>
            {
                string[] parts = road.Split(':', '-', '>');
                var there = (From: parts[0], To: parts[1], Ticks: int.Parse(parts[2]));
                return road.Contains('>') ? new[] { there } : [there, (there.To, there.From, there.Ticks)];
            }).ToArray();
            string[] places = [.. ways.SelectMany(w => new[] { w.From, w.To }).Distinct().Order(StringComparer.Ordinal)];
            var manifest = Manifest(social || regions, ponders);
            Game = EngineSession.Connect(manifest with { CheckpointEncoding = encoding, Enable = [.. manifest.Enable, .. regions ? new[] { "regions" } : []] }, slot);
            foreach (string need in new[] { "pay", "fame", "food" }) Game.DefineNeed(new(need, 100, 0));
            Game.DefineNeed(new("tea", 10, 0));
            foreach (string resource in new[] { "sign", "shift", "bread" }) Game.DefineResource(new(resource, 100_000));
            Game.DefineAction(new("look", 1, "sign", 1, 1, [new("pay", 1)]));
            Game.DefineAction(new("work", 1, "shift", 1, 2, [new("pay", 1)]));
            Game.DefineAction(new("haul", 1, "shift", 1, 2, [new("pay", -90), new("fame", 1)]));
            Game.DefineAction(new("eat", 1, "bread", 1, meal, [new("food", 60)]));
            Game.DefineAction(new("brew", 1, "bread", 1, 1, [new("tea", 6)]));
            foreach (string place in places)
            {
                Game.SupplyTarget(new("see-" + place, "sign", 90_000, 1));
                Game.SupplyTarget(new("desk-" + place, "shift", 90_000, 1));
            }
            if (twoDesks != null) Game.SupplyTarget(new("bench", bench, 90_000, 1));
            Game.SetupAutonomy(new([.. places.Select(p => new Site(p, [.. ways.Where(w => w.From == p).Select(w => w.To)], ["see-" + p, .. twoDesks == null ? new[] { "desk-" + p } : twoDesks == p ? ["desk-" + p, "bench"] : allDesks ? ["desk-" + p] : []]))], Execution: execution, Retention: retention));
            int revision = 0;
            foreach (var (from, to, ticks) in ways.Where(w => w.Ticks > 1))
                Require(Game.ReviseHabitat(new(++revision, "connect", from, to, ticks)), "Setup: a long road.");
            Game.BindActor(new(Me, Me, "person", Capabilities: ["witness"]));
            Game.AddNeed(new(Me, "pay", pay));
            Game.AddNeed(new(Me, "fame", 80));
            Game.EnrollActor(new(Me, "home"));
            if (learnsRoutes) Game.SetRouteLearning(new(Me, 1, "roads"));
        }

        internal void Open(HostManifest manifest, string slot) => Game = EngineSession.Connect(manifest, slot);

        internal Land(string slot) => Game = EngineSession.Connect(Manifest(), slot);

        internal long Now => Game.ReadAutonomy(new()).Tick;
        internal Mind Mind => Game.ReadAutonomy(new(Me)).Actor!;
        /// <summary>The start of the window in which they did it. They can only do it before the window ends.</summary>
        internal long? Done(string id) => Mind.Goals!.Single(g => g.Rule.GoalId == id).Fulfilled;

        /// <param name="refuse">In host execution: the road that is blocked.</param>
        internal void To(long tick, (string From, string To)? refuse = null)
        {
            while (Now < tick)
            {
                bool caughtUp;
                do
                {
                    var now = Game.AdvanceAutonomy(new(host ? Now + 1 : tick, 512, Game.ReadAutonomy(new()).Batch + 1));
                    Log.AddRange(now.Events);
                    Notes.Add(Mind.WaitsAt?.SiteId);
                    caughtUp = now.CaughtUp;
                    if (host && Mind is { Waiting: true } m && (m.Step!.ActionId != null || m.Step.Work != null || Now >= m.Step.DueTick + Late)) Game.RespondAutonomy(new(Me, m.Step!.Token, m.Step.ActionId != null || m.Step.Work != null ? !Fails && (Refuses == null || m.Step.ActionId != Refuses) : refuse != (m.Place, m.Step.Destination))
                        { Work = m.Step.Work is { } work ? new(work.OrderId, work.SubjectId, work.Quantity, work.Output, m.Place, "guild") : null });
                } while (!caughtUp && (Late == 0 || Now < tick));
            }
        }

        internal void Commit(string id, long start, long end, int importance, string? place, bool lead = false, string action = "work", int period = 0)
        {
            string target = place == null ? "ghost" : action is "serve" or "dig" ? "bench" : (action == "look" ? "see-" : "desk-") + place;
            Require(Game.SetCommitment(new(Me, id, "guild", 1, action, start, end, importance, target, period)), $"Setup: {id}.");
            if (lead) Require(Game.ReportDirection(new(Me, id, 1, 1, Now, end + 1_000, place!, target, "guild", "observed")), $"Setup: the way to {id}.");
        }

        /// <summary>Gives them a reason to look at places they haven't seen. There is no ghost and no bread anywhere.</summary>
        internal void Explores(string why, int ticks)
        {
            if (why == "search") Commit("ghost", Now, Now + ticks, 60, null);
            if (why == "hunger") Game.AddNeed(new(Me, "food", 40));
        }

        /// <summary>Sends them to each of these places in turn, so that they remember it, and waits until they are back home.</summary>
        internal void Learn(params string[] places)
        {
            foreach (string place in places)
            {
                Commit("see-" + place, Now, Now + 300, 100, place, lead: true, action: "look");
                for (int i = 0; i < 300 && Done("see-" + place) == null; i++) To(Now + 1);
                Require(Mind.Sightings.Any(s => s.SiteId == place), $"Setup: they never saw {place}. {this}");
            }
            for (int i = 0; i < 300 && Mind is not { Place: "home", Step: null }; i++) To(Now + 1);
            Require(Mind is { Place: "home", Step: null }, $"Setup: they didn't come home. {this}");
            Log.Clear();
        }

        /// <summary>They work at a place they remember, once for each time, and come back home.</summary>
        internal void Work(string place, int times)
        {
            for (int i = 0; i < times; i++)
            {
                long day = Now;
                Commit($"day{i}", day, day + 9, 100, place);
                To(day + 12);
                Require(Done($"day{i}") == day && Mind.Place == "home", $"Setup: they work. {this}");
            }
            Log.Clear();
        }

        internal bool Visited(string place) => Log.Any(e => e.Kind == "arrived" && e.SiteId == place);
        internal int Looks => Log.Count(e => e.Kind == "explore");

        /// <summary>Set off to look somewhere and turned back before they saw anything new.</summary>
        internal string? TurnedBack(IEnumerable<string> known)
        {
            var seen = known.ToHashSet(StringComparer.Ordinal);
            bool looking = false;
            foreach (var e in Log)
            {
                if (e.Kind == "arrived" && seen.Add(e.SiteId!)) looking = false;
                else if (e.Kind == "explore") looking = true;
                else if (looking && e.Kind != "arrived") return $"{e.Tick}:{e.Kind}@{e.SiteId}";
            }
            return null;
        }

        public override string ToString() => string.Join(" ", Log.Where(e => e.Kind != "idle").Select(e => $"{e.Tick}:{e.Kind}@{e.SiteId}{(e.Step == null ? "" : ">" + e.Step.Destination)}"));
        public void Dispose() => Game.Dispose();
    }

    // They know two roads to the yard and like the one they always take, although it's a tick longer. Whether something far there is worth it doesn't depend on a storm somewhere else.
    private static void StormFarAway(string directory)
    {
        var done = new List<string>();
        for (int cost = 4_970; cost <= 4_990; cost++)
        {
            string[] both = [.. new[] { false, true }.Select(storm =>
            {
                using var land = new Land(Path.Combine(directory, $"storm-{cost}-{storm}.sim"), "home-yard:20 home-fork:9 fork-yard:10 home-isle:30", learnsRoutes: true);
                land.Learn("yard");
                for (int i = 0; i < 6; i++) { land.Commit($"day{i}", land.Now, land.Now + 30, 100, "yard"); land.To(land.Now + 50); }
                land.Learn("fork");
                if (storm) Require(land.Game.ReportHazard(new("storm", "site", 50, "storm", land.Now, 1, "watch", ["isle"])), "Setup: a storm.");
                long from = land.Now;
                Require(land.Game.SetCommitment(new(Me, "far", "guild", 1, "work", from, from + 100, 50, "desk-yard", EstimatedCost: cost)), "Setup: something far.");
                land.To(from + 100);
                return $"{land.Log.FirstOrDefault(e => e.Kind == "completed")?.Tick - from}";
            })];
            Require(both[0] == both[1], $"It costs {cost}: {both[0]} ticks without a storm, {both[1]} with one."); done.Add(both[0]);
        }
        Require(done.Distinct().Count() > 1, "Setup: some of them are worth it at once. " + string.Join(" ", done));
    }

    internal static readonly (string Name, Action<string> Run)[] Sections =
    [
        ("way back", WayBack), ("storm far away", StormFarAway), ("only told", OnlyTold), ("two sides", TwoSides), ("halfway", Halfway), ("farther place", FartherPlace), ("smaller lead", SmallerLead), ("sooner job", SoonerJob),
        ("no use", NoUse), ("learned roads", LearnedRoads), ("no strength", NoStrength), ("going home", GoingHome), ("lead they won't follow", LeadTheyWontFollow), ("lead that ends", LeadThatEnds), ("told or remembered", ToldOrRemembered), ("need before a lead", NeedBeforeALead), ("lead to what they need", LeadToWhatTheyNeed), ("need in danger", NeedInDanger), ("something else instead", SomethingElseInstead), ("turning back", TurningBack), ("order in hand", OrderInHand), ("stays with the order", StaysWithTheOrder), ("failed before", FailedBefore), ("tried before", TriedBefore), ("favorite road", FavoriteRoad), ("danger elsewhere", DangerElsewhere), ("danger on the way", DangerOnTheWay),
        ("back and forth", BackAndForth), ("hungry", Hungry), ("starving", Starving), ("worth the same", WorthTheSame), ("home first", HomeFirst), ("random maps", RandomMaps),
        ("blocked order", BlockedOrder), ("order comes first", OrderComesFirst), ("stuck order in danger", StuckOrderInDanger), ("nap with order", NapWithOrder), ("hungry with order", HungryWithOrder), ("small job first", SmallJobFirst), ("small job, then a big one", SmallJobThenBigOne), ("just as much", JustAsMuch), ("home on the way", HomeOnTheWay), ("way gets shorter", WayGetsShorter),
        ("hungry beside an order", HungryBesideOrder), ("order opens while they look", OrderOpensWhileTheyLook), ("nothing to find", NothingToFind), ("time for both", TimeForBoth), ("two places to look at", TwoPlacesToLookAt), ("workshop on the way", WorkshopOnTheWay), ("too late for all of it", TooLateForAllOfIt), ("nobody looks in the fire", NobodyLooksInTheFire), ("unseen place behind the fire", UnseenPlaceBehindTheFire), ("road closed on the way", RoadClosedOnTheWay), ("bread never works", BreadNeverWorks), ("forgets places fast", ForgetsPlacesFast), ("waits, but not forever", WaitsButNotForever), ("comes back from anywhere", ComesBackFromAnywhere), ("nap far away", NapFarAway), ("saved while away", SavedWhileAway), ("leaves for what they know", LeavesForWhatTheyKnow), ("too weak for the order", TooWeakForTheOrder), ("not let through", NotLetThrough), ("stays in the shop", StaysInTheShop), ("waits where they waited last", WaitsWhereTheyWaitedLast), ("border on the way", BorderOnTheWay), ("comes back in time", ComesBackInTime), ("news runs out on the way", NewsRunsOutOnTheWay), ("gone while away", GoneWhileAway), ("long way back", LongWayBack), ("loan before going back", LoanBeforeGoingBack), ("another order", AnotherOrder), ("after a job", AfterAJob), ("straight back", StraightBack), ("border on the long way", BorderOnTheLongWay), ("opens near the meal", OpensNearTheMeal), ("opens where they eat", OpensWhereTheyEat), ("closes on the way", ClosesOnTheWay), ("looks on while tired", LooksOnWhileTired), ("opens while far away", OpensWhileFarAway), ("one-way back", OneWayBack), ("road back is closed", RoadBackIsClosed), ("to the closed road", ToTheClosedRoad), ("lunch beside the order", LunchBesideTheOrder), ("eats if there is time", EatsIfThereIsTime), ("off to something else", OffToSomethingElse), ("second step has its hours", SecondStepHasItsHours), ("meal costs their rest", MealCostsTheirRest), ("workshop opens and closes", WorkshopOpensAndCloses), ("told about wood again", ToldAboutWoodAgain), ("worth less than the way", WorthLessThanTheWay), ("order gives way", OrderGivesWay), ("runs out on the way", RunsOutOnTheWay), ("told with order", ToldWithOrder), ("small work waits", SmallWorkWaits), ("hungry in bed", HungryInBed), ("too late this time", TooLateThisTime), ("order on the way", OrderOnTheWay), ("job takes long", JobTakesLong), ("opening without use", OpeningWithoutUse), ("way back in danger", WayBackInDanger), ("handing it in on the way", HandingItInOnTheWay), ("deliver before leaving", DeliverBeforeLeaving), ("both end together", BothEndTogether), ("takes them longer", TakesThemLonger), ("meal on the way", MealOnTheWay), ("two workshops", TwoWorkshops), ("every step of the order", EveryStepOfTheOrder), ("favorite way back", FavoriteWayBack), ("job takes the material", JobTakesTheMaterial), ("too weak after the job", TooWeakAfterTheJob), ("small job while they wait", SmallJobWhileTheyWait), ("late in danger", LateInDanger), ("only directions", OnlyDirections), ("two-step delayed second step", TwoStepDelayedSecondStep), ("road changes on danger way", RoadChangesOnDangerWay), ("quick retry isolation", QuickRetryIsolation), ("waits at the workshop", WaitsAtTheWorkshop), ("trapped with order", TrappedWithOrder), ("ticket on the way", TicketOnTheWay), ("still thinking", StillThinking), ("goal or job", GoalOrJob)
    ];

    public static void Check(string directory)
    {
        System.Threading.Tasks.Parallel.ForEach(Sections, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, section =>
        {
            string root = Path.Combine(directory, "later-" + section.Name.Replace(' ', '-').Replace("'", ""));
            Directory.CreateDirectory(root);
            section.Run(root);
        });
        Console.WriteLine("PASS: InTimeForLater (#382, #425)");
    }

    private static void WayBack(string root)
    {
        // Ten ticks to the yard, but one back. A look at the hut takes one there and one back.
        for (int spare = 0; spare <= 3; spare++)
        {
            using var land = new Land(Path.Combine(root, $"uphill-{spare}.sim"), "home>yard:10 yard>home:1 home-hut:1");
            land.Learn("yard");
            long now = land.Now;
            land.Commit("job", now + 10 + spare, now + 12 + spare, 90, "yard", lead: true);
            land.Commit("ghost", now, now + 60, 60, null);
            land.To(now + 40);
            Require(land.Done("job") == now + 10 + spare, $"Spare {spare}: they miss the job. {land}");
            Require(land.Log.Any(e => e.Kind == "arrived" && e.SiteId == "hut" && e.Tick < now + 10) == spare >= 2, $"Spare {spare}: {land}");
        }
        // A quick way to the yard, and a very long one back.
        using (var land = new Land(Path.Combine(root, "downhill.sim"), "home>yard:1 yard>shed:50 shed>home:50 home-hut:1"))
        {
            land.Learn("yard", "shed");
            long now = land.Now;
            land.Commit("job", now + 30, now + 40, 90, "yard");
            land.Commit("ghost", now, now + 60, 60, null);
            land.To(now + 45);
            Require(land.Log.Any(e => e.Kind == "arrived" && e.SiteId == "hut" && e.Tick == now + 1) && land.Done("job") == now + 30, $"There is plenty of time for the hut: {land}");
        }
    }

    private static void OnlyTold(string root)
    {
        // They have never been to the yard. It opens at 20 and work takes until 22, so they have to be there when it opens.
        foreach (int road in new[] { 2, 3, 5, 9, 12 })
        {
            using var land = new Land(Path.Combine(root, $"told-{road}.sim"), $"home-square:1 home-yard:1 square-p00:{road} square-p01:{road} square-p02:{road}");
            land.Commit("job", 20, 22, 90, "yard", lead: true);
            land.Commit("ghost", 0, 150, 60, null);
            land.To(130);
            Require(land.Done("job") == 20, $"Road {road}: they miss the job. {land}");
            Require(land.TurnedBack(["home"]) == null, $"Road {road}: they turned back at {land.TurnedBack(["home"])}. {land}");
            Require(land.Log.Count(e => e.Kind == "arrived" && e.SiteId!.StartsWith('p')) == 3, $"Road {road}: in the end they see every place. {land}");
        }
    }

    private static void TwoSides(string root)
    {
        // One job on each side, and the hut is behind the left one. From there it takes 4 to the left and 11 to the right.
        foreach (string why in new[] { "search", "hunger" })
            foreach (int first in new[] { 14, 40 })
                for (int late = 14; late <= 26; late++)
                {
                    using var land = new Land(Path.Combine(root, $"sides-{why}-{first}-{late}.sim"), "home-left:6 home-right:1 left-hut:4");
                    land.Learn("left", "right");
                    long now = land.Now;
                    land.Commit("left", now + first, now + first + 2, 80, "left", lead: true);
                    land.Commit("right", now + late, now + late + 2, 90, "right", lead: true);
                    land.Explores(why, 90);
                    land.To(now + 60);
                    string at = $"For {why}, left at {first}, right at {late}: {land}";
                    Require(land.Done("right") == now + late && land.Done("left") == (first == 40 || late >= 23 ? now + first : null), $"They miss a job. {at}");
                    Require(land.Log.Any(e => e.Kind == "arrived" && e.SiteId == "hut" && e.Tick <= now + late) == late >= 21, $"The hut. {at}");
                    Require(land.TurnedBack(["home", "left", "right"]) == null, $"They turned back. {at}");
                }
    }

    private static void Halfway(string root)
    {
        // The job is open for long, so being late is no danger. But they'd leave for it as soon as it's time.
        foreach (string known in new[] { "square yard", "square", "" })
            for (int opens = 3; opens <= 26; opens++)
            {
                using var land = new Land(Path.Combine(root, $"half-{known.Length}-{opens}.sim"), "home-yard:3 home-square:4 square-p00:3");
                string[] places = known.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                land.Learn(places);
                long now = land.Now;
                land.Commit("job", now + opens, now + opens + 40, 90, "yard", lead: !known.Contains("yard"));
                land.Commit("ghost", now, now + 120, 60, null);
                land.To(now + 90);
                Require(land.TurnedBack([.. places, "home"]) == null, $"Knows {known}, opens at {opens}: they turned back at {land.TurnedBack([.. places, "home"])}. {land}");
                Require(land.Done("job") == now + opens && land.Visited("p00"), $"Knows {known}, opens at {opens}: {land}");
            }
    }

    private static void FartherPlace(string root)
    {
        // The nearest place leads away from the job. The other one is farther, but on the way.
        using var land = new Land(Path.Combine(root, "farther.sim"), "home-yard:5 home-near:4 yard-far:3");
        land.Learn("yard");
        long now = land.Now;
        land.Commit("job", now + 11, now + 13, 90, "yard", lead: true);
        land.Commit("ghost", now, now + 90, 60, null);
        land.To(now + 60);
        string[] order = [.. land.Log.Where(e => e.Kind == "arrived" && e.SiteId is "near" or "far").Select(e => e.SiteId!)];
        Require(order.SequenceEqual(["far", "near"]) && land.Done("job") == now + 11, $"First the place that leaves enough time: {land}");
    }

    private static void SmallerLead(string root)
    {
        // Looking for the ghost would take too long for the big job. The small one next door doesn't.
        using var land = new Land(Path.Combine(root, "smaller.sim"), "home-shop:1 home-yard:5 home-hut:9");
        land.Learn("shop", "yard");
        long now = land.Now;
        land.Commit("ghost", now, now + 90, 60, null);
        land.Commit("small", now, now + 60, 40, "shop", lead: true);
        land.Commit("big", now + 12, now + 14, 90, "yard", lead: true);
        land.To(now + 80);
        Require(land.Done("small") == now && land.Done("big") == now + 12 && land.Visited("hut"), $"They do all three: {land}");
        Require(land.Log.First(e => e.Step != null).Step!.Destination == "shop", $"The small job comes first: {land}");
        // Without the big job there's time for everything, so the search comes first. It's worth more.
        using var free = new Land(Path.Combine(root, "free.sim"), "home-shop:3 home-hut:1");
        free.Commit("ghost", free.Now, free.Now + 90, 60, null);
        free.Commit("small", free.Now, free.Now + 60, 40, "shop", lead: true);
        free.To(free.Now + 80);
        Require(free.Log.First(e => e.Step != null).Step!.Destination == "hut" && free.Done("small") != null, $"The search comes first: {free}");
    }

    private static void SoonerJob(string root)
    {
        // They are at home, after a look at the hut or without one. The small job opens first, but after it they'd be late for the big one.
        foreach (string why in new[] { "search", "nothing" })
            for (int late = 16; late <= 22; late++)
            {
                using var land = new Land(Path.Combine(root, $"sooner-{why}-{late}.sim"), "home-hut:1 home-shop:2 home-yard:5");
                land.Learn("shop", "yard");
                long now = land.Now;
                land.Explores(why, 90);
                land.Commit("small", now + 12, now + 14, 75, "shop");
                land.Commit("big", now + late, now + late + 2, 90, "yard");
                land.To(now + 60);
                // Two ticks of work, two back home and five to the yard.
                Require(land.Visited("hut") == (why == "search") && land.Done("big") == now + late && land.Done("small") == (late >= 21 ? now + 12 : null), $"After {why}, big at {late}: {land}");
            }
        // The same with directions to the small one.
        foreach (string why in new[] { "search", "nothing" })
            for (int late = 10; late <= 23; late++)
            {
                using var land = new Land(Path.Combine(root, $"told-{why}-{late}.sim"), "home-hut:1 home-shop:5 home-yard:5");
                land.Learn("yard");
                long now = land.Now;
                land.Explores(why, 3);
                land.Commit("small", now + 8, now + 10, 75, "shop", lead: true);
                land.Commit("big", now + late, now + late + 2, 90, "yard");
                land.To(now + 60);
                Require(land.Done("big") == now + late && land.Done("small") == (late >= 20 ? now + 8 : null) && land.Visited("hut") == (why == "search"), $"After {why}, big at {late}: {land}");
            }
    }

    private static void NoUse(string root)
    {
        // The yard opens later, but they can't work there. So they look for the ghost as if there were no yard.
        string Run(string? why)
        {
            using var land = new Land(Path.Combine(root, $"use-{why}.sim"), "home-yard:1 home-square:1 square-p00:9 square-p01:9", social: true);
            land.Learn("yard");
            long now = land.Now;
            if (why != null) land.Commit("job", now + 12, now + 14, 90, "yard", lead: why == "denied");
            if (why == "denied") Require(land.Game.ReportFacility(new(Me, "yard", "guild", 1, now, false, false, [])), "Setup: no access.");
            if (why == "heard") land.Game.RecordSocial(new("rumour", now, Me, "see", Subject: "yard", Predicate: "availability", Value: "empty", Until: now + 500));
            land.Commit("ghost", now, now + 90, 60, null);
            land.To(now + 40);
            Require((land.Done("ghost") == null) && (why != "open" || land.Done("job") == now + 12), $"{why}: {land}");
            return land.ToString();
        }
        string without = Run(null);
        foreach (string why in new[] { "open", "denied", "heard" })
            Require(Run(why) == without == (why != "open"), $"Yard {why}:\n{Run(why)}\n{without}");
        // In a fire they don't go there either.
        foreach (bool fire in new[] { false, true })
        {
            using var land = new Land(Path.Combine(root, $"fire-{fire}.sim"), "home-yard:1 home-hut:9");
            land.Learn("yard");
            long now = land.Now;
            land.Commit("job", now + 12, now + 14, 90, "yard");
            land.Commit("ghost", now, now + 90, 60, null);
            if (fire) Require(land.Game.ReportHazard(new("fire", "site", 100, "fire", now, now + 60, 1, "watch", ["yard"])), "Setup: fire.");
            land.To(now + 10);
            Require(land.Visited("hut") == fire, $"Fire {fire}: {land}");
        }
    }

    private static void LearnedRoads(string root)
    {
        // The short road to the yard was blocked once, so they like the long one better. In a hurry they take the short one.
        foreach (string why in new[] { "search", "hunger" })
        {
            using var land = new Land(Path.Combine(root, $"roads-{why}.sim"), "home-yard:6 home-field:4 field-yard:4 home-hut:3", execution: "host", learnsRoutes: true);
            land.Learn("field");
            long start = land.Now;
            land.Commit("see-yard", start, start + 60, 100, "yard", lead: true, action: "look");
            land.To(start + 7, refuse: ("home", "yard"));
            for (int i = 0; i < 80 && land.Mind is not { Place: "home", Step: null }; i++) land.To(land.Now + 1);
            Require(land.Done("see-yard") != null && land.Log.Any(e => e.Step?.Destination == "field"), $"Setup: they went around. {land}");
            long now = land.Now;
            Require(land.Game.KnownSite(new(Me, "yard")).TravelTicks == 8, "Setup: they like the long way better.");
            land.Log.Clear();
            land.Explores(why, 60);
            land.Commit("job", now + 13, now + 15, 90, "yard");
            land.To(now + 20);
            // Back from the hut at 7. The short road takes six ticks, the one they like better takes eight.
            Require(land.Log.Any(e => e.Step?.Destination == "hut") && land.Done("job") == now + 13, $"There is just enough time for the hut and the job, by the short road, for {why}: {land}");
        }
    }

    private static void NoStrength(string root)
    {
        // It takes three ticks to the hut and two to work there, so today is too late. They only look if there is a
        // tomorrow, the window is long enough and they have the strength.
        foreach (var (name, end, action, look) in new[] { ("tomorrow", 4, "work", true), ("weak", 4, "haul", false), ("short", 1, "work", false) })
        {
            using var land = new Land(Path.Combine(root, $"next-{name}.sim"), "home-hut:3", pay: 80);
            land.Commit("ghost", 0, end, 60, null, action: action, period: 50);
            land.To(49);
            Require(land.Looks > 0 == look, $"{name}: {land}");
        }
    }

    private static void GoingHome(string root)
    {
        // After the search they are at the hut. They only go home if they'd be there before they have to leave again.
        for (int opens = 9; opens <= 24; opens++)
            foreach (int length in new[] { 2, 12 })
            {
                using var land = new Land(Path.Combine(root, $"home-{opens}-{length}.sim"), "home-hut:4 hut-yard:3 home-yard:6");
                land.Learn("yard");
                long now = land.Now;
                land.Commit("ghost", now, now + 6, 60, null);
                land.Commit("job", now + opens, now + opens + length, 50, "yard");
                land.To(now + opens + 20);
                string at = $"Opens at {opens} for {length}: {land}";
                Require(land.Visited("hut") && land.Done("job") == now + opens, $"They work. {at}");
                // Home by 8. From there it's 6 to the yard, and they can only wait until it opens if it stays open for long.
                bool home = length == 12 ? opens >= 8 : opens - 6 >= 8;
                Require(land.Log.Any(e => e.Kind == "return" && e.Tick < now + opens) == home, $"Home {home}. {at}");
                Require(land.Log.Count(e => e.Kind == "arrived" && e.SiteId == "home" && e.Tick <= now + opens) == (home ? 1 : 0), $"They don't go back and forth. {at}");
                long act = land.Log.First(e => e.Kind == "act").Tick - now;
                Require(act == (home && length == 12 ? opens + 6 : opens), $"They start at {act}. {at}");
            }
    }

    private static void BackAndForth(string root)
    {
        // The desk is three ticks from home and the square is one. They leave home when they have to, and don't turn around at the square.
        for (int opens = 5; opens <= 20; opens += 5)
            for (int spare = 0; spare <= 9; spare++)
            {
                using var land = new Land(Path.Combine(root, $"forth-{opens}-{spare}.sim"), "home-square:1 square-lane:1 lane-yard:1");
                land.Learn("yard");
                long now = land.Now;
                land.Commit("job", now + opens, now + opens + 2 + spare, 90, "yard");
                land.To(now + opens + 6);
                string at = $"Opens at {opens}, {spare} to spare: {land}";
                Require(land.Done("job") == now + opens && land.Log.First(e => e.Kind == "act").Tick == now + opens + (spare >= 3 ? 3 : 0), $"They are on time. {at}");
                Require(land.Log.First(e => e.Step != null).Tick == now + opens - (spare >= 3 ? 0 : 3) && land.Log.All(e => e.Kind != "return" || e.Tick > now + opens), $"They set off once. {at}");
            }
    }

    private static void Hungry(string root)
    {
        // They're hungry, and the only place they haven't seen is behind the hut. The small job is worth less than the hunger, the big one more.
        for (int late = 8; late <= 18; late++)
        {
            using var land = new Land(Path.Combine(root, $"hungry-{late}.sim"), "home-hut:1 hut-far:5 home-yard:1");
            land.Learn("hut", "yard");
            long now = land.Now;
            land.Commit("small", now + late - 1, now + late + 1, 10, "hut");
            land.Commit("big", now + late, now + late + 2, 100, "yard");
            land.Explores("hunger", 0);
            land.To(now + 40);
            // Six ticks there, six back home and one to the yard.
            Require(land.Done("big") == now + late && land.Log.Any(e => e.Kind == "arrived" && e.SiteId == "far" && e.Tick < now + late) == late >= 13, $"Big at {late}: {land}");
        }
        // Ten ticks to the yard, but one back. And the other way around.
        foreach (var (there, back) in new[] { (10, 1), (1, 10) })
            for (int late = 10; late <= 14; late++)
            {
                using var land = new Land(Path.Combine(root, $"slope-{there}-{late}.sim"), $"home>yard:{there} yard>home:{back} home-hut:1");
                land.Learn("yard");
                long now = land.Now;
                land.Commit("job", now + late, now + late + 2, 90, "yard");
                land.Explores("hunger", 0);
                land.To(now + 40);
                Require(land.Done("job") == now + late && land.Log.Any(e => e.Kind == "arrived" && e.SiteId == "hut" && e.Tick < now + late) == (there == 1 || late >= 12), $"{there} there, {back} back, opens at {late}: {land}");
            }
    }

    private static void Starving(string root)
    {
        // The only place they haven't seen is 101 ticks away. A need this small is worth 100 at most, so less than the way. With nothing left they go at once.
        foreach (var (left, job) in new[] { (0, true), (0, false), (3, true), (3, false) })
        {
            using var land = new Land(Path.Combine(root, $"starving-{left}-{job}.sim"), "home-yard:1 home-far:101");
            land.Learn("yard");
            long now = land.Now;
            if (job) land.Commit("job", now + 20, now + 22, 100, "yard");
            land.Game.AddNeed(new(Me, "tea", left));
            land.To(now + 130);
            string at = $"{left} left, job {job}: {land}";
            long gone = land.Log.First(e => e.Kind == "explore").Tick - now;
            // Without a job, nothing makes them think again at once.
            Require(!job || gone == (left > 0 ? 22 : 0), $"They go after {gone}. {at}");
            Require(land.Visited("far"), $"They get there. {at}");
            Require(!job || land.Done("job") == (left > 0 ? now + 20 : null), $"The job. {at}");
        }
    }

    private static void WorthTheSame(string root)
    {
        // Both are worth 3,600, less the way. It's four ticks to the place they haven't seen, and there's no time for both.
        for (int way = 2; way <= 9; way++)
        {
            using var land = new Land(Path.Combine(root, $"worth-{way}.sim"), $"home-yard:{way} home-hut:4");
            land.Learn("yard");
            long now = land.Now;
            land.Commit("job", now + way + 1, now + way + 3, 36, "yard");
            land.Explores("hunger", 0);
            land.To(now + 40);
            bool hungerFirst = way >= 4;
            Require(land.Log.First(e => e.Step != null).Step!.Destination == (hungerFirst ? "hut" : "yard") && land.Done("job") == (hungerFirst ? null : now + way + 1), $"{way} ticks to work: {land}");
        }
        // They could work at home for a little pay. Someone with nothing to eat looks for food instead, even if that takes too long for the job.
        foreach (int food in new[] { 0, 40 })
        {
            using var land = new Land(Path.Combine(root, $"little-{food}.sim"), "home-yard:1 home-far:30", pay: 60);
            land.Learn("yard");
            long now = land.Now;
            land.Game.AddNeed(new(Me, "food", food));
            land.Commit("job", now + 20, now + 22, 100, "yard");
            land.To(now + 40);
            Require(land.Log.First(e => e.Step != null).Kind == "explore" == (food == 0), $"{food} left: {land}");
        }
    }

    private static void HomeFirst(string root)
    {
        // They finish work at the mill, two ticks from home. To the yard it's five from the mill, but 14 from home, back over the mill.
        // Or home is on the way: three from there. Nothing leads from the yard straight back home.
        foreach (var (roads, there, home) in new[] { ("home>mill:9 mill>home:2 home>yard:20 mill>yard:5 yard>mill:5", 9, 14), ("mill-home:2 home>yard:3 mill>yard:9 yard>mill:9", 2, 3) })
            for (int late = 6; late <= 30; late++)
            {
                using var land = new Land(Path.Combine(root, $"first-{home}-{late}.sim"), roads);
                land.Learn("mill", "yard");
                long now = land.Now;
                long done = now + there + 2;
                land.Commit("first", now, now + 20, 100, "mill");
                land.Commit("job", done + late, done + late + 2, 90, "yard");
                land.To(done + 40);
                string at = $"{home} from home, {late} to go: {land}";
                Require(land.Log.First(e => e.Kind == "completed").Tick == done, $"Setup: done at the mill. {at}");
                Require(land.Done("job") == done + late, $"They are on time. {at}");
                Require(land.Log.Any(e => e.Kind == "arrived" && e.SiteId == "home" && e.Tick < done + late) == late >= 2 + home, $"Home only if there's time. {at}");
            }
    }

    private static void LeadTheyWontFollow(string root)
    {
        // After the job at the mill they'd be late at the yard, so they won't go there. Then it doesn't keep them from looking either.
        // The yard is one tick away, so they see it on the way, or three, and then they only know it from what they were told.
        (string Looks, Land Land) Run(int road, int opens, bool mill)
        {
            var land = new Land(Path.Combine(root, $"wont-{road}-{opens}-{mill}.sim"), $"home-yard:{road} home-mill:3 home-a:2 home-b:2 home-c:2 home-d:2 home-e:2 home-f:2");
            land.Commit("ghost", 0, 90, 60, null);
            land.Commit("big", 20, 22, 90, "yard", lead: true);
            if (mill) land.Commit("mid", opens, 60, 70, "mill", lead: true);
            land.To(80);
            return (string.Join(" ", land.Log.Where(e => e.Kind == "explore" && e.Tick < 20).Select(e => $"{e.Tick}>{e.Step!.Destination}")), land);
        }
        foreach (int road in new[] { 1, 3 })
        {
            var (alone, first) = Run(road, 0, false);
            using (first) Require(first.Done("big") == 20 && alone.Length > 0 && first.Visited("d") && first.Log.Any(e => e.Kind == "arrived" && e.SiteId == "yard" && e.Tick < 10) == (road == 1), $"Setup: {first}");
            for (int opens = 11; opens <= 19; opens++)
            {
                var (looks, land) = Run(road, opens, true);
                using (land)
                {
                    // Two ticks of work, three back home and the road to the yard.
                    bool follows = opens + 2 + 3 + road <= 20;
                    string at = $"Yard at {road}, mill at {opens}";
                    Require(land.Done("big") == 20 && land.Done("mid") == opens, $"{at}, they do both: {land}");
                    Require(land.Log.First(e => e.Kind == "act").SiteId == (follows ? "mill" : "yard"), $"{at}: {land}");
                    Require(follows || looks == alone, $"{at}, they look as if it weren't there: {looks}\n{alone}");
                }
            }
        }
        // It's the other way round if the lead is worth more than what they remember.
        for (int opens = 11; opens <= 19; opens++)
        {
            using var land = new Land(Path.Combine(root, $"more-{opens}.sim"), "home-yard:3 home-mill:3 home-a:2 home-b:2 home-c:2 home-d:2 home-e:2 home-f:2");
            land.Learn("yard");
            long now = land.Now;
            land.Commit("ghost", now, now + 90, 60, null);
            land.Commit("small", now + 20, now + 22, 70, "yard");
            land.Commit("lead", now + opens, now + opens + 2, 90, "mill", lead: true);
            land.To(now + 80);
            Require(land.Done("lead") == now + opens && land.Done("small") == (opens + 2 + 3 + 3 <= 20 ? now + 20 : null), $"Mill at {opens}: {land}");
        }
        // Directions to a place they remember and where they often did it. That counts for more, but they still want to be there when it opens.
        foreach (int times in new[] { 0, 3 })
            for (int opens = 5; opens <= 16; opens++)
            {
                using var land = new Land(Path.Combine(root, $"both-{times}-{opens}.sim"), "home-yard:3 home-square:4 square-p00:3");
                land.Learn("square", "yard");
                land.Work("yard", times);
                long now = land.Now;
                land.Commit("job", now + opens, now + opens + 40, 90, "yard", lead: true);
                land.Commit("ghost", now, now + 120, 60, null);
                land.To(now + 90);
                Require(land.TurnedBack(["home", "square", "yard"]) == null && land.Done("job") == now + opens && land.Visited("p00"), $"Did it {times} times, opens at {opens}: they turned back at {land.TurnedBack(["home", "square", "yard"])}. {land}");
            }
    }

    private static void LeadThatEnds(string root)
    {
        // They were told about the yard, but only until some time. The mill opens first. From there it's two ticks of work and five to the yard.
        for (int until = 16; until <= 21; until++)
        {
            using var land = new Land(Path.Combine(root, $"until-{until}.sim"), "home-hut:1 home-mill:2 home-yard:3");
            land.Commit("ghost", 0, 3, 60, null);
            land.Commit("mid", 10, 60, 70, "mill", lead: true);
            land.Commit("big", 16, 40, 90, "yard");
            Require(land.Game.ReportDirection(new(Me, "big", 1, 1, 0, until + 1, "yard", "desk-yard", "guild", "observed")), "Setup: directions.");
            for (int t = 1; t <= 60; t++)
            {
                land.To(t);
                Require(land.Mind.Choice is not { Reason: "investigate" or "commitment", GoalId: "big" } why || why.WindowEnd == 40, $"The job is open until 40, not {land.Mind.Choice}.");
            }
            string[] work = [.. land.Log.Where(e => e.Kind == "act").Select(e => e.SiteId!)];
            // They're at the yard at 17. The directions have to hold until then.
            Require(land.Visited("hut") && work.SequenceEqual(until >= 17 ? ["mill", "yard"] : ["yard", "mill"]), $"Directions until {until}: {land}");
        }
    }

    private static void ToldOrRemembered(string root)
    {
        // The mill opens at 10 and takes ten ticks of work, then it's five to the yard. The yard opens at 16, and work there takes two.
        // They are late for the opening, but not for the work. It makes no difference whether they remember the yard or were told about it.
        foreach (bool told in new[] { false, true })
            for (int length = 9; length <= 13; length++)
            {
                using var land = new Land(Path.Combine(root, $"told-{told}-{length}.sim"), "home-mill:2 home-yard:3");
                land.Game.DefineAction(new("build", 1, "shift", 1, 10, [new("pay", 1)]));
                if (!told) land.Learn("yard");
                long now = land.Now;
                land.Commit("mid", now + 10, now + 60, 70, "mill", lead: true, action: "build");
                land.Commit("big", now + 16, now + 16 + length, 90, "yard", lead: told);
                land.To(now + 70);
                string[] work = [.. land.Log.Where(e => e.Kind == "act").Select(e => e.SiteId!)];
                Require(land.Done("mid") == now + 10 && land.Done("big") == now + 16, $"They do both: {land}");
                Require(work.SequenceEqual(length >= 11 ? ["mill", "yard"] : ["yard", "mill"]), $"Told {told}, open for {length}: {land}");
            }
    }

    private static void NeedBeforeALead(string root)
    {
        // Nothing they know of helps, so they'd look at the hut next door. Someone told them about work at the yard, worth 1,997. With 55 left the need is worth 2,024 there, with 56 it's 1,935.
        // If they could use a little pay, the work is worth 2,076, and the need 2,115 with 54 left.
        foreach (string more in new[] { "nothing", "a search", "a little pay" })
            foreach (int food in new[] { 0, 30, 54, 55, 56, 90 })
            {
                using var land = new Land(Path.Combine(root, $"lead-{more}-{food}.sim"), "home-hut:1 home-yard:3", pay: more == "a little pay" ? 60 : 100);
                land.Game.AddNeed(new(Me, "food", food));
                land.Commit("job", 0, 60, 20, "yard", lead: true);
                if (more == "a search") land.Commit("ghost", 0, 60, 60, null);
                land.To(40);
                string at = $"{food} left and {more}: {land}";
                bool looks = food <= (more == "a little pay" ? 54 : 55) || more == "a search";
                Require(land.Log.First(e => e.Step != null).Step is { } first && first.Destination == (looks ? "hut" : "yard") && first.Purpose == (looks ? "explore" : "seek"), $"They set off. {at}");
                Require(land.Done("job") == 0 && (!looks || land.Visited("hut")), $"They do both. {at}");
            }
        // If there's nowhere left to look, the need keeps them from nothing.
        using var known = new Land(Path.Combine(root, "known.sim"), "home-hut:1 home-yard:3");
        known.Learn("hut", "yard");
        long day = known.Now;
        known.Game.AddNeed(new(Me, "food", 0));
        known.Commit("job", day, day + 60, 20, "yard", lead: true);
        known.To(day + 10);
        Require(known.Log.First(e => e.Step != null).Step!.Destination == "yard" && known.Done("job") == day, $"Nowhere left to look: {known}");
    }

    private static void LeadToWhatTheyNeed(string root)
    {
        // They have no food left and know nowhere to get any. Someone told them about work in the kitchen at the yard, where they can eat. So they don't look around for food.
        // They'd still look around for tea first, if that's worth more. The work is worth 2,196, tea 2,499 with 50 left and 2,024 with 55 left.
        foreach (string order in new[] { "none", "can't start" })
            foreach (var (tea, first) in new[] { (100, "yard"), (55, "yard"), (50, "hut"), (0, "hut") })
            {
                using var land = Kitchen($"told-{order}-{tea}");
                land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Start: 50)]));
                if (order != "none") Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", 200, 5)), "Setup: order.");
                land.Game.DefineNeed(new("rest", 100, 0));
                land.Game.AddNeed(new(Me, "rest", 60));
                land.Game.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 20, [new("rest", 12)], StopThreshold: 90));
                land.Game.AddNeed(new(Me, "food", 0));
                land.Game.AddNeed(new(Me, "green tea", tea));
                land.Commit("job", 0, 60, 20, "yard", lead: true, action: "serve");
                Goes(land, first, $"Order {order}, {tea} tea");
            }
        // Work that costs food is no way to get food.
        using var costs = Kitchen("costs");
        costs.Game.AddNeed(new(Me, "food", 40));
        costs.Game.AddNeed(new(Me, "green tea", 100));
        costs.Commit("job", 0, 60, 20, "yard", lead: true, action: "dig");
        Goes(costs, "hut", "The work costs food");

        Land Kitchen(string name)
        {
            var land = new Land(Path.Combine(root, name + ".sim"), "home-hut:1 home-yard:3", execution: "host", twoDesks: "yard", bench: "bread");
            land.Game.DefineNeed(new("green tea", 100, 0));
            land.Game.DefineAction(new("serve", 1, "bread", 1, 2, [new("food", 1)]));
            land.Game.DefineAction(new("dig", 1, "bread", 1, 2, [new("pay", 1), new("food", -10)]));
            land.Game.DefineAction(new("steep", 1, "bread", 1, 2, [new("green tea", 1)]));
            return land;
        }

        static void Goes(Land land, string first, string name)
        {
            land.To(1);
            Require((land.Log.FirstOrDefault(e => e.Step != null)?.Step ?? land.Mind.Step)?.Destination == first, $"{name}: {land.Mind.Choice} {land}");
        }
    }

    private static void NeedInDanger(string root)
    {
        // At home it's dangerous. If a need is worth more than the danger, they look around for it, and it comes before a smaller lead as usual. Otherwise the search or the lead is worth the danger.
        foreach (string first in new[] { "explore", "seek", "shelter" })
            foreach (int food in new[] { 0, 100 })
            {
                using var land = new Land(Path.Combine(root, $"danger-{first}-{food}.sim"), "home-hut:1 home-yard:3");
                Require(land.Game.ReportHazard(new("mud", "site", 10, "mud", 0, 200, 1, "watch", ["home"])), "Setup: danger.");
                land.Game.AddNeed(new(Me, "food", food));
                if (first != "shelter") land.Commit("job", 0, 60, 60, first == "seek" ? "yard" : null, lead: first == "seek");
                land.To(1);
                Require(land.Log.First(e => e.Step != null).Step is { } step && step.Purpose == (food == 0 ? "explore" : first) && step.Destination == (first == "seek" && food > 0 ? "yard" : "hut"), $"{food} left, first {first}: {land}");
            }
    }

    private static void SomethingElseInstead(string root)
    {
        // Nothing they know of helps, but they wouldn't look around now for another reason. Then it doesn't keep them from following a lead either.
        void Check(string name, Land land, string first)
        {
            using (land)
            {
                land.To(land.Now + 1);
                Require((land.Log.FirstOrDefault(e => e.ActorId == Me && e.Step != null)?.Step ?? land.Mind.Step)?.Destination == first, $"{name}: {land.Mind.Choice} {land.Mind.Step} {land}");
            }
        }

        // An open job at a place they know comes before looking around, whatever it's worth. Here it's less than the lead.
        foreach (int lead in new[] { 10, 40 })
        {
            var land = new Land(Path.Combine(root, $"open-{lead}.sim"), "home-hut:1 home-yard:3 home-shop:2");
            land.Learn("shop");
            land.Game.AddNeed(new(Me, "food", 0));
            land.Commit("near", land.Now, land.Now + 60, 20, "shop");
            land.Commit("far", land.Now, land.Now + 60, lead, "yard", lead: true);
            Check($"Open job, lead {lead}", land, lead == 10 ? "shop" : "yard");
        }
        // So does giving something back.
        foreach (int lead in new[] { 40, 60 })
        {
            var land = new Land(Path.Combine(root, $"loan-{lead}.sim"), "home-hut:1 home-yard:3 home-attic:2", execution: "host");
            land.Learn("attic");
            land.Game.AddNeed(new(Me, "food", 0));
            land.Game.BindActor(new("house", "house", "institution"));
            land.Game.BindActor(new("keeper", "keeper", "person"));
            land.Game.AddNeed(new("keeper", "pay", 100));
            land.Game.EnrollActor(new("keeper", "attic"));
            land.Game.ReportFacility(new(Me, "attic", "guild", 1, land.Now, true, true, []));
            Require(land.Game.BorrowAsset(new("kit", "tool", "house", "house", Me, "guild", "lent", land.Now, "home", "good", land.Now, [new AssetReturnSite("attic")], ["keeper"], Importance: 50)), "Setup: loan.");
            land.Commit("job", land.Now, land.Now + 60, lead, "yard", lead: true);
            Check($"Loan, lead {lead}", land, lead == 40 ? "attic" : "yard");
        }
        // While they think about a goal of their own they don't look around.
        {
            var land = new Land(Path.Combine(root, "thinks.sim"), "home-hut:1 home-yard:3", ponders: true);
            land.Game.AddNeed(new(Me, "food", 0));
            land.Commit("job", 0, 60, 20, "yard", lead: true);
            Require(land.Game.SetAmbition(new(Me, "fame", 1, 4_000, Depth: 3, Budget: 1) { Rivals = [new("pay", 4_000)] }), "Setup: a goal.");
            Check("Thinks", land, "yard");
        }
        // They know what would help, but have to earn the pay for it first. That's worth 3,900 with both steps.
        foreach (int lead in new[] { 30, 60 })
        {
            var land = new Land(Path.Combine(root, $"earns-{lead}.sim"), "home-hut:1 home-yard:3", pay: 40);
            land.Game.DefineAction(new("meal", 1, "sign", 1, 1, [new("food", 60), new("pay", -50)]));
            land.Game.DefineAction(new("earn", 1, "shift", 1, 1, [new("pay", 20)]));
            land.Game.AddNeed(new(Me, "food", 0));
            land.Commit("job", 0, 60, lead, "yard", lead: true);
            land.To(1);
            Require(lead == 30 ? land.Log.First(e => e.Kind == "act").Step is { ActionId: "earn", NextAction: "meal" } : land.Log.First(e => e.Step != null).Step!.Destination == "yard", $"Earns, lead {lead}: {land.Mind.Choice} {land}");
            land.Dispose();
        }
        // Worth exactly the same: the need comes first, as it always does.
        foreach (int food in new[] { 50, 51 })
        {
            var land = new Land(Path.Combine(root, $"same-{food}.sim"), "home-hut:3 home-yard:3");
            land.Game.AddNeed(new(Me, "food", food));
            land.Commit("job", 0, 60, 25, "yard", lead: true);
            Check($"{food} left, worth the same at 50", land, food == 50 ? "hut" : "yard");
        }
    }

    private static void TurningBack(string root)
    {
        // The small job is only open at 12, so they'd leave at 10. If the big one opens at 12 too, they'd turn around at the shop. So they don't even go.
        for (int opens = 11; opens <= 14; opens++)
        {
            using var land = new Land(Path.Combine(root, $"both-{opens}.sim"), "home-shop:2 home-yard:5");
            land.Learn("shop", "yard");
            long now = land.Now;
            land.Commit("small", now + 12, now + 14, 40, "shop");
            land.Commit("big", now + opens, now + 60, 90, "yard");
            land.To(now + 60);
            Require(land.Visited("shop") == opens >= 13 && land.Done("small") == (opens >= 13 ? now + 12 : null) && land.Done("big") == now + opens, $"Big one opens at {opens}: {land}");
        }
    }

    private static void OrderInHand(string root)
    {
        // The same with an order in hand. If it can't start yet, they do something else in the meantime, and with a need at 0 they look around.
        // If the need is only low, the lead is better. Danger on the way there changes nothing about that, unless the lead isn't worth it.
        // An order they can work on comes before looking around.
        foreach (var (order, worth, pay, food, lead, first) in new[]
        {
            ("stuck", 30, 60, 0, 20, "hut"), ("stuck", 30, 60, 60, 20, "yard"), ("stuck", 30, 100, 0, 20, "hut"), ("stuck", 30, 100, 60, 20, "yard"), ("stuck, big danger", 30, 100, 0, 20, "hut"), ("stuck, big danger", 30, 100, 60, 20, "home"),
            ("stuck, nap", 30, 100, 0, 20, "hut"), ("stuck, nap", 30, 100, 60, 20, "yard"), ("handed in", 30, 100, 0, 20, "hut"), ("handed in", 30, 100, 60, 20, "yard"),
            ("can start", 30, 100, 0, 20, "home"), ("can start", 30, 60, 0, 20, "home"), ("can start", 30, 100, 0, 40, "yard"), ("can start", 30, 60, 0, 40, "yard"),
            // A look at the sign at home is worth 119, so more than an order worth 100. Then the order is no reason to stay.
            ("can start", 1, 40, 0, 20, "hut"), ("can start", 1, 40, 60, 20, "yard")
        })
        foreach (int danger in order == "stuck, big danger" ? new[] { 10 } : [0, 5])
        {
            using var land = new Land(Path.Combine(root, $"order-{order}-{worth}-{pay}-{food}-{lead}-{danger}.sim"), "home-hut:1 home-yard:3", execution: "host", pay: pay);
            land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Start: order.StartsWith("stuck") ? 50 : 0)]));
            Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", 200, worth)), "Setup: order.");
            if (order == "stuck, nap")
            {
                land.Game.DefineNeed(new("rest", 100, 0));
                land.Game.AddNeed(new(Me, "rest", 60));
                land.Game.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 20, [new("rest", 12)], StopThreshold: 90));
            }
            if (!order.StartsWith("stuck")) land.Game.ReportFacility(new(Me, "home", "guild", 1, 0, true, true, []));
            if (order == "handed in") land.Game.DepositOrder(new("coat-order", Me, "coat", 1, "raw", "home", "guild", 0, 1, 0, 90, 1));
            if (danger > 0) Require(land.Game.ReportHazard(new("mud", "site", danger, "mud", 0, 200, 1, "watch", ["yard"])), "Setup: danger.");
            land.Game.AddNeed(new(Me, "food", food));
            land.Commit("job", 0, 60, lead, "yard", lead: true);
            land.To(1);
            string at = $"{order}, worth {worth}, {pay} pay, {food} food, lead {lead}, danger {danger}: {land.Mind.Choice} {land.Mind.Step} {land}";
            Require((land.Mind.Step?.Destination ?? land.Mind.Place) == first && land.Mind.Step?.ActionId == null, at);
            Require(first != "home" || land.Mind.Choice?.Reason == (order == "stuck, big danger" ? "observation" : "order"), $"They stay with the order. {at}");
        }
        // An open job they know comes before looking around, so the better of two leads wins, with an order that can't start or without one.
        foreach (bool order in new[] { false, true })
            foreach (var (mill, yard) in new[] { (40, 60), (60, 40), (10, 15) })
            {
                using var land = new Land(Path.Combine(root, $"two-{order}-{mill}-{yard}.sim"), "home-hut:1 home-yard:3 home-mill:3", execution: "host");
                land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Start: 50)]));
                if (order) Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", 200, 5)), "Setup: order.");
                land.Game.AddNeed(new(Me, "food", 0));
                land.Commit("near", 0, 60, 20, "home", action: "look");
                land.Commit("one", 0, 60, mill, "mill", lead: true);
                land.Commit("two", 0, 60, yard, "yard", lead: true);
                land.To(1);
                string first = mill == 10 ? "home" : mill > yard ? "mill" : "yard";
                Require((land.Log.FirstOrDefault(e => e.Step != null)?.Step ?? land.Mind.Step) is { } step && step.Destination == first && step.ActionId == (first == "home" ? "look" : null), $"Order {order}, mill {mill}, yard {yard}: {land.Mind.Choice} {land}");
            }
    }

    private static void StaysWithTheOrder(string root)
    {
        // With an order in hand they wait where they are for something that has to wait for the big job. So looking around for joy is no reason not to follow a lead.
        // If nothing waits, they'd look around first, unless the order can't start yet. They'd also look around if they're in danger where they are, because then they don't wait there.
        // Without any joy at all, they look around either way.
        foreach (int joy in new[] { 0, 5 })
        foreach (string order in new[] { "handed in", "stuck", "handed in, danger", "stuck, danger", "handed in, danger here", "stuck, danger here" })
            foreach (var (food, first) in new[] { (60, order.EndsWith("here") ? "hut" : "lane"), (100, order is "stuck" or "stuck, danger" ? "lane" : "hut") })
            {
                using var land = new Land(Path.Combine(root, $"stays-{joy}-{order}-{food}.sim"), "home-hut:1 home-lane:1 home-shop:5 home-yard:3", execution: "host", twoDesks: "shop");
                land.Game.DefineNeed(new("joy", 100, 0));
                land.Game.DefineAction(new("dine", 1, "shift", 1, 1, [new("food", 60)]));
                land.Game.DefineAction(new("dance", 1, "bread", 1, 1, [new("joy", 60)]));
                land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Start: order.StartsWith("handed in") ? 0 : 500)]));
                land.Learn("shop", "yard");
                long now = land.Now;
                Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 600, 5)), "Setup: order.");
                if (order.StartsWith("handed in"))
                {
                    land.Game.ReportFacility(new(Me, "home", "guild", 1, now, true, true, []));
                    land.Game.DepositOrder(new("coat-order", Me, "coat", 1, "raw", "home", "guild", 0, 1, now, now + 90, 1));
                }
                if (order.Contains("danger")) Require(land.Game.ReportHazard(new("mud", "site", 1, "mud", now, now + 200, 1, "watch", [order.EndsWith("here") ? "home" : "shop"])), "Setup: danger.");
                land.Game.AddNeed(new(Me, "food", food));
                land.Game.AddNeed(new(Me, "joy", joy));
                land.Commit("small", now, now + 60, 20, "lane", lead: true, action: "look");
                land.Commit("big", now + 8, now + 10, 90, "yard", action: "look");
                land.To(now + 1);
                Require((land.Log.FirstOrDefault(e => e.Step != null)?.Step ?? land.Mind.Step)?.Destination == (joy == 0 ? "hut" : first), $"{order}, {food} food, {joy} joy: {land.Mind.Choice} {land}");
            }
    }

    private static void FailedBefore(string root)
    {
        // Work at the yard failed once, so they only expect two thirds of 6,000 from it. Someone sends them there again. The search is worth 4,500.
        // One worth 3,500 isn't.
        foreach (var (fails, search) in new[] { (false, 45), (true, 45), (true, 35) })
        {
            using var land = new Land(Path.Combine(root, $"failed-{fails}-{search}.sim"), "home-yard:3 home-hut:3", execution: "host");
            land.Learn("yard");
            if (fails)
            {
                long day = land.Now;
                land.Commit("day", day, day + 5, 100, "yard");
                land.Fails = true;
                land.To(day + 12);
                land.Fails = false;
                Require(land.Mind.Place == "home" && land.Mind.Experience.Single(e => e.TargetId == "desk-yard") is { Wins: 0, Losses: 1 }, $"Setup: it failed once. {land}");
                land.Log.Clear();
            }
            long now = land.Now;
            land.Commit("ghost", now, now + 60, search, null);
            land.Commit("job", now, now + 60, 60, "yard", lead: true);
            land.To(now + 50);
            Require(land.Log.First(e => e.Step != null).Step!.Destination == (fails && search == 45 ? "hut" : "yard") && land.Done("job") == now, $"Failed {fails}, search {search}: {land}");
        }
        // It worked six times, but that was long ago and they forgot the way. They still expect more from it: 40 times 1.75 is more than 60, but not more than 80.
        foreach (var (times, search) in new[] { (0, 60), (6, 60), (6, 80) })
        {
            using var land = new Land(Path.Combine(root, $"forgot-{times}-{search}.sim"), "home-yard:4 home-hut:3", retention: 50);
            land.Learn("yard");
            land.Work("yard", times);
            land.To(land.Now + 60);
            Require(land.Mind.Sightings.All(s => s.SiteId != "yard") && (land.Mind.Experience.SingleOrDefault(e => e.ActionId == "work")?.Wins ?? 0) == times, $"Setup: they forgot the yard. {land}");
            land.Log.Clear();
            long now = land.Now;
            land.Commit("ghost", now, now + 40, search, null);
            land.Commit("job", now, now + 40, 40, "yard", lead: true);
            land.To(now + 40);
            Require(land.Log.First(e => e.Step != null).Step!.Destination == (times == 6 && search == 60 ? "yard" : "hut") && land.Done("job") == now, $"Worked {times} times, search {search}: {land}");
        }
    }

    private static void TriedBefore(string root)
    {
        // What often worked counts for more: 40 times 1.75 is more than 60. So the search leaves time for it.
        foreach (int times in new[] { 0, 6 })
        {
            using var land = new Land(Path.Combine(root, $"tried-{times}.sim"), "home-yard:3 home-a:4 home-b:4 home-c:4 home-d:4 home-e:4 home-f:4", twoDesks: "yard");
            land.Learn("yard");
            land.Work("yard", times);
            long now = land.Now;
            land.Commit("ghost", now, now + 90, 60, null);
            // Either desk will do, but they only know that one of them is good.
            Require(land.Game.SetCommitment(new(Me, "job", "guild", 1, "work", now + 21, now + 23, 40, null, 0)), "Setup: job.");
            land.To(now + 40);
            Require(land.Log.Count(e => e.Kind == "explore") >= 3 && land.Done("job") == (times == 6 ? now + 21 : null), $"Worked {times} times: {land}");
        }
    }

    private static void FavoriteRoad(string root)
    {
        // From home it's five ticks to the yard past the alley and six past the mill. The alley was blocked, so they like the mill better.
        for (int opens = 14; opens <= 30; opens++)
            foreach (var (length, looks) in new[] { (2, true), (7, true), (20, true), (2, false), (7, false), (20, false) })
            {
                using var land = new Land(Path.Combine(root, $"road-{opens}-{length}-{looks}.sim"), "home-alley:1 alley-yard:4 home-mill:1 mill-yard:5 home-hut:2", execution: "host", learnsRoutes: true);
                land.Learn("alley", "mill");
                long day = land.Now;
                land.Commit("see-yard", day, day + 200, 100, "yard", lead: true, action: "look");
                land.To(day + 12, refuse: ("alley", "yard"));
                for (int i = 0; i < 80 && (land.Done("see-yard") == null || land.Mind is not { Place: "home", Step: null }); i++) land.To(land.Now + 1);
                Require(land.Done("see-yard") != null && land.Game.KnownSite(new(Me, "yard")).TravelTicks == 6, $"Setup: they like the long way better. {land}");
                land.Log.Clear();
                long now = land.Now;
                if (looks) land.Commit("ghost", now, now + 4, 60, null);
                land.Commit("job", now + opens, now + opens + length, 50, "yard");
                land.To(now + opens + length + 10);
                string at = $"Opens at {opens} for {length}, looks for the other one {looks}: {land}";
                string[] ways = [.. land.Log.Where(e => e.Kind != "awaiting" && e.Step != null && e.Tick <= now + opens + length).Select(e => e.Step!.Destination)];
                Require(land.Done("job") == now + opens, $"They work. {at}");
                string[] first = looks ? ["hut", "home"] : [];
                Require(ways.Take(first.Length + 3).SequenceEqual([.. first, "mill", "yard", "yard"]) || ways.Take(first.Length + 3).SequenceEqual([.. first, "alley", "yard", "yard"]), $"They go home once and set off once. {at}");
            }
    }

    private static void DangerElsewhere(string root)
    {
        // A danger at a place they don't need changes nothing. If it's at home, they don't go home, but they are still in time.
        foreach (bool looks in new[] { true, false })
        for (int opens = 9; opens <= 24; opens += 3)
        {
            string Run(string? danger)
            {
                using var land = new Land(Path.Combine(root, $"danger-{opens}-{danger}-{looks}.sim"), "home-hut:4 hut-yard:3 home-lane:2 lane-yard:4 home-bog:1");
                land.Learn("lane", "yard", "bog");
                long now = land.Now;
                if (looks) land.Commit("ghost", now, now + 6, 60, null);
                land.Commit("job", now + opens, now + opens + 2, 50, "yard");
                if (danger is "bog" or "yard") Hazard(now);
                land.To(now + 1);
                if (danger == "home") Hazard(now + 1);
                land.To(now + opens + 20);
                Require((land.Visited("hut") || !looks) && land.Done("job") == now + opens, $"Danger at {danger}, opens at {opens}: {land}");
                return land.ToString();
                void Hazard(long tick) => Require(land.Game.ReportHazard(new("mud", "site", 5, "mud", tick, tick + 200, 1, "watch", [danger!])), "Setup: danger.");
            }
            string calm = Run(null);
            Require(Run("bog") == calm, $"Opens at {opens}: {Run("bog")}\n{calm}");
            if (looks) Run("home");
            // Work itself can be dangerous. If it's worth that, they still set off in time.
            Run("yard");
        }
    }

    private static void DangerOnTheWay(string root)
    {
        // Home is dangerous, so they shelter next door. The way to work leads through home. They go once, and don't turn around there to shelter again.
        foreach (bool looks in new[] { true, false })
            for (int opens = 9; opens <= 24; opens += 3)
                foreach (int length in new[] { 2, 20 })
                {
                    using var land = new Land(Path.Combine(root, $"through-{opens}-{length}-{looks}.sim"), "home-hut:1 home-yard:6 home-bog:1");
                    land.Learn("yard", "bog");
                    long now = land.Now;
                    if (looks) land.Commit("ghost", now, now + 4, 60, null);
                    land.Commit("job", now + opens, now + opens + length, 50, "yard");
                    land.To(now + 3);
                    Require(land.Game.ReportHazard(new("mud", "site", 5, "mud", now + 3, now + 200, 1, "watch", ["home"])), "Setup: danger.");
                    land.To(now + opens + 30);
                    string at = $"Opens at {opens} for {length}, looks for the other one {looks}: {land}";
                    Require(land.Visited("hut") == looks, $"Setup: {at}");
                    Require(land.Log.Count(e => e.Kind == "shelter" && e.Tick < now + opens + 6) <= 1, $"They shelter once. {at}");
                    Require(land.Done("job") == now + opens, $"They work. {at}");
                }
        // While they wait for that, they still set off in time for a smaller job that they reach without going through home.
        for (int opens = 9; opens <= 24; opens += 3)
        {
            using var land = new Land(Path.Combine(root, $"around-{opens}.sim"), "home-hut:1 home-yard:6 home-bog:1 bog-cave:3");
            land.Learn("yard", "bog", "cave");
            long now = land.Now;
            land.Commit("ghost", now, now + 4, 60, null);
            land.Commit("job", now + opens, now + opens + 30, 50, "yard");
            land.Commit("small", now + opens - 1, now + opens + 1, 40, "cave");
            land.To(now + 3);
            Require(land.Game.ReportHazard(new("mud", "site", 5, "mud", now + 3, now + 200, 1, "watch", ["home"])), "Setup: danger.");
            land.To(now + opens + 40);
            Require(land.Done("small") == now + opens - 1 && land.Done("job") == now + opens, $"Opens at {opens}, both: {land}");
        }
    }

    private static void RandomMaps(string root)
    {
        int looked = 0, met = 0, waited = 0, hungry = 0;
        System.Threading.Tasks.Parallel.For(0, 400, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var random = new Random(seed);
            // Every place has a road from an earlier one and a road back to an earlier one, not always the same.
            // From the places they know, there is a way home that they know.
            string[] places = ["home", .. "abcdefgh"[..random.Next(4, 9)].Select(c => c.ToString())];
            var roads = new Dictionary<(string, string), int>();
            var parent = new Dictionary<string, string>();
            var known = new List<string> { "home" };
            for (int i = 1; i < places.Length; i++)
            {
                parent[places[i]] = places[random.Next(i)];
                roads[(parent[places[i]], places[i])] = random.Next(1, 7);
                bool learned = known.Contains(parent[places[i]]) && random.Next(2) == 0;
                roads[(places[i], random.Next(3) > 0 ? parent[places[i]] : learned ? known[random.Next(known.Count)] : places[random.Next(i)])] = random.Next(1, 7);
                if (learned) known.Add(places[i]);
            }
            for (int i = random.Next(4); i > 0; i--)
                if (random.Next(places.Length) is var a && random.Next(places.Length) is var b && a != b) roads.TryAdd((places[a], places[b]), random.Next(1, 7));
            // Nobody can know that the way back from a place they never saw is longer, so here it isn't.
            foreach (var ((from, to), ticks) in roads.ToArray())
                if (!known.Contains(to)) roads[(to, from)] = Math.Min(roads.GetValueOrDefault((to, from), ticks), roads[(from, to)]);
            string start = Path.Combine(root, $"map-{seed}.sim");
            string text = string.Join(" ", roads.Select(r => $"{r.Key.Item1}>{r.Key.Item2}:{r.Value}"));
            using (var land = new Land(start, text))
            {
                land.Learn([.. known.Skip(1)]);
                known = [.. land.Mind.Sightings.Select(s => s.SiteId)];
                land.Game.Save();
            }
            if (known.Count == places.Length || known.Count < 2) return;
            string[] near = [.. places.Where(p => !known.Contains(p) && known.Contains(parent[p]))];
            var jobs = new List<(string Id, int Start, int End, int Importance, string Place, bool Lead)>();
            foreach (var (id, importance) in new[] { ("top", 90), ("next", 75) }[..random.Next(1, 3)])
            {
                bool lead = random.Next(2) == 0;
                string place = lead && near.Length > 0 && random.Next(2) == 0 ? near[random.Next(near.Length)] : known[random.Next(1, known.Count)];
                int opens = random.Next(3, 45);
                jobs.Add((id, opens, opens + 2 + random.Next(3) * random.Next(6), importance, place, lead));
            }
            Land Run(string why)
            {
                string slot = start + "." + why;
                File.Copy(start, slot);
                var land = new Land(slot);
                long now = land.Now;
                foreach (var job in jobs) land.Commit(job.Id, now + job.Start, now + job.End, job.Importance, job.Place, job.Lead);
                land.Explores(why, 100);
                land.To(now + 80);
                return land;
            }
            using Land without = Run("nothing");
            foreach (string why in new[] { "search", "hunger" })
            {
                using Land with = Run(why);
                string about = $"Map {seed}, {text}, knows {string.Join(",", known)}, jobs {string.Join(" ", jobs)}:\n{with}\nwithout {why}:\n{without}";
                Require(with.Done("top") != null || without.Done("top") == null, $"The {why} made them miss the best job. {about}");
                // A job that opens while they do another one can end a search. Otherwise nothing does.
                Require(jobs.Count > 1 || with.TurnedBack(known) == null, $"They turned back at {with.TurnedBack(known)}. {about}");
                if (why == "hunger")
                {
                    if (with.Looks > 0) System.Threading.Interlocked.Increment(ref hungry);
                    continue;
                }
                if (with.Looks > 0) System.Threading.Interlocked.Increment(ref looked);
                if (with.Done("top") != null) System.Threading.Interlocked.Increment(ref met);
                if (with.Looks > 0 && with.Log.First(e => e.Kind == "explore").Tick > with.Log[0].Tick + 1) System.Threading.Interlocked.Increment(ref waited);
            }
        });
        Require(hungry > 150 && looked > 150 && met > 150 && waited > 20, $"Setup: {hungry} hungry, {looked} looked, {met} met the job, {waited} waited first.");
    }
}
