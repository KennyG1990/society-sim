#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SocietySim.Hosting;

// #503: a work order that can't go on doesn't keep them from looking for something they have nothing left of.
internal static partial class InTimeForLaterContract
{
    /// <summary>There is bread in the hall, but they don't know that.</summary>
    private static Land Hungry(string root, string order, int food, string danger = "none", string roads = "home-hall:1 home-attic:3", int within = 1_000, long from = 500, int importance = 50, bool allDesks = false, string learns = "")
    {
        var land = new Land(Path.Combine(root, $"beside-{Guid.NewGuid():N}.sim"), roads, execution: "host", twoDesks: "hall", bench: "bread", allDesks: allDesks);
        if (learns != "") land.Learn(learns.Split(' '));
        land.Game.AddNeed(new(Me, "food", food));
        if (order != "none") Give(land, order == "expired" ? "no tool" : order, importance, from, within: order == "expired" ? 1 : within);
        if (danger != "none") land.Game.ReportHazard(new("fire", "site", 1, "fire", land.Now, land.Now + 400, 1, "watch", [danger]));
        return land;
    }

    private static string Steps(Land land) => string.Join(" ", land.Log.Where(e => e.Step != null && e.Kind is not ("awaiting" or "return") || e.Kind.StartsWith("sustained")).Select(e => $"{e.Tick}:{e.Kind}>{e.Step?.Destination}"));

    private static void Loses(Land land, string need, int by) =>
        Require(land.Game.ReportNeedDelta(new(Manifest().World, "less-" + need, Me, need, -by, land.Now, "guild", "test")), $"Setup: less {need}.");

    private static long? Ate(Land land) => land.Log.FirstOrDefault(e => e.Step?.ActionId == "eat")?.Tick;

    private static void HungryBesideOrder(string root)
    {
        // With nothing left they look for food as soon as they would without the order.
        foreach (string danger in new[] { "none", "attic", "isle" })
        {
            string roads = "home-hall:1 home-attic:3" + (danger == "isle" ? " isle-rock:1" : "");
            using var free = Hungry(root, "none", 0, danger, roads);
            free.To(100);
            Require(Ate(free) != null, $"Setup: without an order they find the bread. {free}");
            // Only somebody with an order needs a note of what they've left for.
            Require(free.Notes.All(n => n != "explore"), $"danger {danger}: a note without an order. {free}");
            foreach (string order in Blocked.Append("expired"))
            {
                using var land = Hungry(root, order, 0, danger, roads);
                land.To(100);
                Require(Ate(land) == Ate(free), $"{order}, danger {danger}: they eat at {Ate(land)}, without an order at {Ate(free)}. {land}");
                Require(land.Notes.Contains("explore"), $"{order}, danger {danger}: no note of what they've left for. {land}");
            }
            // With only a little left they wait beside the order, unless it's handed in.
            foreach (string order in Blocked)
            {
                using var land = Hungry(root, order, 1, danger, roads);
                land.To(100);
                Require((Ate(land) == null) == (order != "handed in"), $"{order}, danger {danger}, a little food: they eat at {Ate(land)}. {land}");
                Require(order == "handed in" || land.Log.All(e => e.Kind is "idle" or "awaiting"), $"{order}, danger {danger}, a little food: they stay. {land}");
            }
        }
    }

    // It opens while they're on their way to the hall. Whatever is worth more comes first, and then the other. A meal is worth 84.
    private static void OrderOpensWhileTheyLook(string root)
    {
        foreach (int importance in new[] { 1, 50, 95 })
        {
            using var land = Hungry(root, "too early", 0, roads: "home-hall:5", within: 40, from: 3, importance: importance);
            land.To(80);
            long work = land.Log.First(e => e.Kind == "operate").Tick;
            Require(OrderDone(land) && Ate(land) is long ate && ate < work == (importance < 95), $"Worth {importance}: they eat at {Ate(land)} and work at {work}. {land}");
        }
    }

    // The workshop is open for some ticks and closed for some, again and again, and the bread is two roads away. They don't walk to and fro for good, but do
    // both, whether or not they know where the bread is, and also if the order is worth more than anything else.
    private static void WorkshopOpensAndCloses(string root)
    {
        var shifts = from near in new[] { 1, 2, 3, 6 } from far in new[] { 1, 2, 3, 12 } from open in new[] { 2, 3, 8 } from shut in new[] { 2, 5, 12 } from phase in new[] { 0, 1, 3 } from kind in new[] { (Knows: false, Worth: 50), (Knows: true, Worth: 50), (Knows: false, Worth: 100) } select (near, far, open, shut, phase, kind.Knows, kind.Worth);
        Parallel.ForEach(shifts, new ParallelOptions { MaxDegreeOfParallelism = 4 }, s =>
        {
            using var land = Hungry(root, "none", 0, roads: $"home-lane:{s.near} lane-hall:{s.far}", learns: s.Knows ? "lane hall" : "");
            bool Open(long tick) => (tick + s.phase) % (s.open + s.shut) >= s.shut;
            bool said = Open(land.Now);
            Give(land, said ? "open" : "closed", s.Worth);
            for (int i = 1, revision = 1; i <= 200; i++)
            {
                land.To(i);
                // Nobody closes it while they're at work.
                if (Open(i) == said || land.Mind.Step?.Work != null) continue;
                said = !said;
                land.Game.ReportFacility(new(Me, "home", "guild", ++revision, land.Now, said, true, []));
            }
            Require(OrderDone(land) && Ate(land) != null, $"{s}: they eat at {Ate(land)}. {land}");
        });
    }

    // The guild says every few ticks that there's wood, but there isn't enough of it.
    private static void ToldAboutWoodAgain(string root)
    {
        foreach (int every in new[] { 1, 2, 3, 5 })
        {
            using var land = Hungry(root, "none", 0, roads: "home-lane:1 lane-hall:1");
            land.Game.DefineResource(new("wood", 100));
            land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Resource: "wood", Units: 5)]));
            for (int i = 0; i <= 60; i++)
            {
                land.To(i);
                if (i % every == 0) land.Game.ReportFacility(new(Me, "home", "guild", i / every + 1, land.Now, true, true, [], ["wood"]));
                if (i == 0) Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", 1_000, 50)), "Setup: an order.");
            }
            Require(Ate(land) is < 10, $"Every {every} ticks: they eat at {Ate(land)}. {land}");
        }
    }

    // They don't need much tea, and it's further away than it's worth. Without the order they'd still go, because they have nothing else to do.
    private static void WorthLessThanTheWay(string root)
    {
        foreach (int far in new[] { 99, 100, 150 })
            foreach (string order in Blocked.Prepend("none"))
            {
                using var land = Hungry(root, order, 100, roads: $"home-hall:{far}", from: 900);
                land.Game.AddNeed(new(Me, "tea", 0));
                land.To(300);
                Require(land.Log.FirstOrDefault(e => e.Step?.ActionId == "brew")?.Tick == far, $"{order}, {far} away: they drink. {land}");
            }
    }

    // A meal has to wait for a job, and there's no joy left. They could go on with the order, but the meal is worth more, so they don't. Then the order doesn't keep them from
    // looking for some joy either.
    private static void OrderGivesWay(string root)
    {
        foreach (string order in new[] { "none", "closed", "open" })
        {
            using var land = new Land(Path.Combine(root, $"gives-way-{order}.sim"), "home-hut:1 home-lane:1 home-shop:5 home-yard:3", execution: "host", twoDesks: "shop");
            land.Game.DefineNeed(new("joy", 100, 0));
            land.Game.DefineAction(new("dine", 1, "shift", 1, 1, [new("food", 60)]));
            land.Game.DefineAction(new("dance", 1, "bread", 1, 1, [new("joy", 60)]));
            land.Learn("shop", "yard");
            long now = land.Now;
            if (order != "none") Give(land, order, 5);
            land.Game.AddNeed(new(Me, "food", 60));
            land.Game.AddNeed(new(Me, "joy", 0));
            for (int k = 0; k < 3; k++) land.Commit("big" + k, now + 8 + 8 * k, now + 10 + 8 * k, 90, "yard", action: "look");
            land.To(now + 80);
            Require(land.Log.First(e => e.Kind == "explore").Tick == now, $"{order}: they look for joy at once. {land}");
            Require(order != "open" || OrderDone(land), $"They do the order later. {land}");
        }
    }

    // They walk to a job, and their last food goes on the way. The order at home opens at the same time or stays closed. They turn off to look for food, as they would without it.
    private static void RunsOutOnTheWay(string root)
    {
        long? free = null;
        foreach (string order in new[] { "none", "closed", "too early" })
        {
            using var land = Hungry(root, "none", 100, roads: "home-lane:2 lane-yard:2 yard-attic:2 lane-hall:1", allDesks: true, learns: "lane yard attic");
            Require(land.Mind.Sightings.All(s => s.SiteId != "hall"), $"Setup: they don't know the hall. {land}");
            long now = land.Now;
            land.Commit("job", now + 20, now + 23, 95, "attic");
            if (order != "none") Give(land, order, from: now + 15);
            land.To(now + 15);
            Require(land.Mind.Step?.Destination == "lane", $"Setup, {order}: they've left for the job. {land}");
            Loses(land, "food", 100);
            land.To(now + 120);
            free ??= Ate(land) - now;
            Require(free == 17 && Ate(land) - now == free, $"{order}: they eat at {Ate(land) - now}, without an order at {free}. {land}");
        }
    }

    // There's nothing to find. They look at each place once and then wait for the order where they are.
    private static void NothingToFind(string root)
    {
        using var land = new Land(Path.Combine(root, "nothing.sim"), "home-hut:1 hut-shed:1 home-attic:3", execution: "host");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed", within: 300);
        land.To(100);
        Require(string.Join(" ", land.Log.Where(e => e.Kind == "explore").Select(e => e.Step!.Destination)) == "hut shed hut home attic", $"They look at each place once. {land}");
        Require(land.Mind.Place == "attic" && land.Log.All(e => e.Tick < 20 || e.Kind is "idle" or "awaiting"), $"Then they wait. {land}");
        land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
        land.To(120);
        Require(OrderDone(land), $"They go on with the order when it opens. {land}");
    }

    // They have nothing left and set off for the hall. The workshop opens while they're on the first road. In the lane, the order is worth more than the bread, but they only
    // turn back if there isn't enough time for both.
    private static void TimeForBoth(string root)
    {
        foreach (bool knows in new[] { false, true })
            for (int within = 8; within <= 24; within++)
            {
                using var land = Hungry(root, "none", 0, roads: "home-lane:3 lane-hall:4", learns: knows ? "lane hall" : "lane");
                long now = land.Now;
                Give(land, "closed", 100, within: within);
                land.To(now + 1);
                Require(land.Mind.Step?.Destination == "lane", $"Setup: they've set off. {land}");
                land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
                land.To(now + 80);
                long? work = land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick - now, hall = land.Log.FirstOrDefault(e => e.Step?.Destination == "hall")?.Tick - now;
                // The way back from the lane, two ticks of work and one for handing in. With the meal, that's 7 and 1 and 7 ticks before the work. If they don't know what's in
                // the hall, they look and turn back, because the order is worth more than bread.
                bool hopeless = within < 9, both = within >= (knows ? 18 : 17);
                string got = $"off to the hall at {hall}, work at {work}, order done {OrderDone(land)}";
                Require(got == (hopeless ? "off to the hall at 3, work at , order done False" : both ? $"off to the hall at 3, work at {(knows ? 15 : 14)}, order done True" : "off to the hall at 12, work at 6, order done True"),
                    $"They know the hall {knows}, due in {within}: {got}. {land}");
            }
    }

    // The order opens at home when they're on their way to a place they haven't seen. There's nothing there, and the bread is one place further. An order worth less than bread
    // waits until they've eaten. For one that's worth more they go back after the first place.
    private static void TwoPlacesToLookAt(string root)
    {
        foreach (int importance in new[] { 50, 100 })
        {
            using var land = Hungry(root, "closed", 0, roads: "home-lane:3 lane-hall:4", importance: importance);
            land.To(1);
            land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.To(80);
            long? work = land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick;
            Require(OrderDone(land) && (Ate(land), work) == (importance == 50 ? (7, 15) : (16, 6)), $"Worth {importance}: they eat at {Ate(land)} and work at {work}. {land}");
        }
    }

    // The workshop is in the lane, on their way to the bread. If it opens before they get there and is worth more, they do the order right away.
    private static void WorkshopOnTheWay(string root)
    {
        foreach (bool knows in new[] { false, true })
            foreach (int importance in new[] { 50, 100 })
            {
                using var land = Hungry(root, "none", 0, roads: "home-lane:3 lane-hall:4", learns: knows ? "lane hall" : "lane");
                long now = land.Now;
                Give(land, "closed", importance, where: "lane");
                land.To(now + 1);
                land.Game.ReportFacility(new(Me, "lane", "guild", 2, land.Now, true, true, []));
                land.To(now + 80);
                long? work = land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick;
                Require(OrderDone(land) && work < Ate(land) == (importance == 100) && (importance == 50 || work == now + 3), $"They know the bread {knows}, worth {importance}: they eat at {Ate(land)} and work at {work}. {land}");
            }
    }

    // There's no time left for the second step, whatever they do. So they don't turn back for the first one before they've eaten.
    private static void TooLateForAllOfIt(string root)
    {
        using var land = Hungry(root, "none", 0, roads: "home-lane:3 lane-hall:4", learns: "lane hall");
        long now = land.Now;
        land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "half", 2), new("sew", "half", "done", 1, Start: now + 1, End: now + 4)]));
        land.Game.ReportFacility(new(Me, "home", "guild", 1, now, false, true, []));
        Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 1_000, 100)), "Setup: an order.");
        land.To(now + 1);
        land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
        land.To(now + 60);
        Require(Ate(land) == now + 7 && land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick == now + 15, $"They eat at {Ate(land)}. {land}");
    }

    // They've looked in the lane, and the only other place is on fire. They'd never go there, so they go on with the order. If they can't, they wait where they are.
    private static void NobodyLooksInTheFire(string root)
    {
        foreach (bool opens in new[] { true, false })
        {
            using var land = Hungry(root, "closed", 0, roads: "home-lane:3 lane-hall:4");
            land.To(1);
            if (opens) land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.Game.ReportHazard(new("fire", "site", 100, "fire", land.Now, 400, 1, "watch", ["hall"]));
            land.To(80);
            Require(Ate(land) == null && OrderDone(land) == opens && land.Mind.Place == (opens ? "home" : "lane"), $"The workshop opens {opens}: they {(opens ? "work" : "wait in the lane")} and don't go into the fire. {land}");
        }
    }

    // The only place they haven't seen is behind the fire. They wait where they are, and don't go home.
    private static void UnseenPlaceBehindTheFire(string root)
    {
        using var land = new Land(Path.Combine(root, "behind.sim"), "home-lane:3 lane-hall:4 hall-attic:1", execution: "host");
        land.Learn("lane", "hall");
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed");
        long now = land.Now;
        land.To(now + 1);
        Require(land.Mind.Step is { Purpose: "explore", Destination: "lane" }, $"Setup: they're off to the attic. {land}");
        land.Game.ReportHazard(new("fire", "site", 100, "fire", land.Now, now + 400, 1, "watch", ["hall"]));
        land.To(now + 80);
        Require(land.Mind.Place == "lane" && !land.Log.Any(e => e.Tick > now + 3 && e.Step != null), $"They wait in the lane. {land}");
    }

    // They walk to something else that's worth more than looking for food. That isn't looking, so an order that's worth more makes them turn back.
    private static void OffToSomethingElse(string root)
    {
        using var land = new Land(Path.Combine(root, "something-else.sim"), "home-lane:3 lane-shop:4 shop-hall:1", execution: "host", twoDesks: "shop");
        land.Game.DefineNeed(new("joy", 100, 0, 9));
        land.Game.DefineAction(new("dance", 1, "shift", 1, 1, [new("joy", 60)]));
        land.Learn("lane", "shop");
        land.Game.AddNeed(new(Me, "joy", 30));
        land.Game.AddNeed(new(Me, "food", 0));
        Give(land, "closed");
        long now = land.Now;
        land.To(now + 1);
        Require(land.Mind.Step is { Purpose: "seek", Destination: "lane" } && land.Mind.Choice?.Reason != "explore", $"They're off to dance, not to look around: {land.Mind.Choice}. {land}");
    }

    // The second step of the order has its own hours. They only eat first if they're back in time for them.
    private static void SecondStepHasItsHours(string root)
    {
        foreach (var (opens, ends, first) in new[] { (8, 12, "order"), (8, 14, "order"), (9, 16, "order"), (10, 17, "order"), (8, 1_000, "meal") })
        {
            using var land = Hungry(root, "none", 20, roads: "home-lane:2 lane-hall:6", learns: "lane hall");
            long now = land.Now;
            land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "half", 2), new("sew", "half", "done", 1, Start: now + opens, End: now + ends)]));
            land.Game.ReportFacility(new(Me, "home", "guild", 1, now, false, true, []));
            Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 1_000, 95)), "Setup: an order.");
            land.To(now + 1);
            land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.To(now + 100);
            Require(OrderDone(land) && Ate(land) is long ate && ate < land.Log.First(e => e.Kind == "operate").Tick == (first == "meal"), $"From {opens} to {ends}: the {first} comes first. {land}");
        }
    }

    // The meal takes so much out of them that they couldn't do the order any more.
    private static void MealCostsTheirRest(string root)
    {
        foreach (int costs in new[] { 10, 40 })
        {
            using var land = new Land(Path.Combine(root, $"costs-{costs}.sim"), "home-lane:2 lane-hall:2", execution: "host", twoDesks: "hall");
            land.Learn("lane", "hall");
            long now = land.Now;
            land.Game.AddNeed(new(Me, "food", 0));
            land.Game.DefineNeed(new("rest", 100, 0));
            land.Game.AddNeed(new(Me, "rest", 50));
            land.Game.DefineAction(new("feast", 1, "shift", 1, 1, [new("food", 100), new("rest", -costs)]));
            land.Game.DefineProcedure(new("carve", 1, [new("cut", "raw", "done", 2, Effects: [new("rest", -30)])]));
            land.Game.ReportFacility(new(Me, "home", "guild", 1, now, false, true, []));
            Require(land.Game.OpenOrder(new("coat-order", Me, "coat", 1, "raw", "carve", 1, "done", "home", "guild", now + 1_000, 100)), "Setup: an order.");
            land.To(now + 1);
            Require(land.Mind.Step is { Destination: "lane", NextAction: "feast" }, $"Setup: they've set off. {land}");
            land.Game.ReportFacility(new(Me, "home", "guild", 2, land.Now, true, true, []));
            land.To(now + 60);
            long? feast = land.Log.FirstOrDefault(e => e.Step?.ActionId == "feast")?.Tick, work = land.Log.FirstOrDefault(e => e.Kind == "operate")?.Tick;
            Require(OrderDone(land) && (feast < work) == (costs == 10), $"It costs {costs}: they eat at {feast} and work at {work}. {land}");
        }
    }

    // They've been told where there's a job. Whether they go there or look for food first is the same as without the order. Only afterwards they don't go home.
    private static void ToldWithOrder(string root)
    {
        foreach (int importance in new[] { 10, 60, 99 })
        {
            string? free = null;
            foreach (string order in Blocked.Prepend("none"))
            {
                using var land = Hungry(root, order, 0, roads: "home-hall:4 home-attic:3");
                land.Commit("job", land.Now, 60, importance, "attic", lead: true);
                land.To(40);
                free ??= Steps(land);
                Require(Steps(land) == free, $"{order}, job worth {importance}: {Steps(land)}\nWithout an order: {free}");
            }
        }
        // With a little food left they don't look for more, so that's no reason to stay either.
        foreach (string order in Blocked.Where(o => o != "handed in"))
        {
            using var land = Hungry(root, order, 1, roads: "home-hall:4 home-attic:3", allDesks: true);
            land.Commit("job", land.Now, 60, 10, "attic", lead: true);
            land.To(40);
            Require(Steps(land).StartsWith("0:seek>attic 3:act>attic"), $"{order}: they do the job. {Steps(land)}");
        }
    }

    // They could work at home for a little pay, but that would make them late for the job in the attic. Someone with nothing left to eat waits for neither, and
    // someone with a little left and an order they can't go on with does the job.
    private static void SmallWorkWaits(string root)
    {
        foreach (int food in new[] { 0, 1 })
        {
            string? free = null;
            foreach (string order in Blocked.Prepend("none"))
            {
                using var land = Hungry(root, order, food, allDesks: true, learns: "attic");
                long now = land.Now;
                Loses(land, "pay", 90);
                land.Commit("job", now + 3, now + 5, 95, "attic");
                land.To(now + 30);
                free ??= Steps(land);
                Require(food == 0 ? Steps(land) == free : order == "none" || Steps(land).StartsWith($"{now}:seek>attic {now + 3}:act>attic"), $"{order}, food {food}: {Steps(land)}\nWithout an order: {free}");
            }
        }
    }

    // They lie down with some food left, and it's gone while they sleep. Only then do they get up to look for some.
    private static void HungryInBed(string root)
    {
        foreach (int food in new[] { 0, 1 })
            foreach (bool ghost in new[] { false, true })
                foreach (string order in Blocked.Prepend("none").Where(o => o != "closed"))
                {
                    using var land = Hungry(root, order, 100);
                    land.Game.DefineNeed(new("rest", 100, 0));
                    land.Game.AddNeed(new(Me, "rest", 20));
                    land.Game.DefineSustainedActivity(new("nap", 1, "home", 1, 1, 60, [new("rest", 1)], StopThreshold: 90, SafeToInterruptBeforeMin: true));
                    if (ghost) land.Commit("ghost", 10, 60, 95, null);
                    long asleep = 0;
                    for (int i = 1; i <= 90; i++)
                    {
                        land.To(i);
                        if (i == 10) Loses(land, "food", 100 - food);
                        var nap = land.Game.SustainedActivityStatus(new(Me)).Active.SingleOrDefault();
                        void Say(string phase, bool now = false) => land.Game.ReportSustainedActivity(new(Manifest().World, $"{phase}-{i}", Me, nap!.OccurrenceId, "nap", phase, land.Now, now ? 0 : (int)(land.Now - asleep), SafeInterrupt: true));
                        if (nap?.State == "entering") { asleep = land.Now; Say("entered", true); }
                        else if (nap?.State == "occupied") Say("occupied");
                        else if (nap?.State == "releasing") Say("released");
                    }
                    // Something they promised to do but know no place for is a reason to get up and look around.
                    bool gets = food == 0 || order is "none" or "handed in";
                    string start = $"0:sustainedStart> {(ghost ? 11 : 62)}:explore>hall {(ghost ? 12 : 63)}:";
                    Require(gets ? Steps(land).StartsWith(start) && Ate(land) != null : Steps(land) == "0:sustainedStart>", $"{order}, food {food}, something promised {ghost}: {Steps(land)}");
                }
    }
}
